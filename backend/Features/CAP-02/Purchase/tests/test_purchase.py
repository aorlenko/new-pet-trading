"""Run with python backend/Features/CAP-02/Purchase/tests/test_purchase.py <API DLL>."""

import json
import sqlite3
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, contextmanager
from decimal import Decimal
from http.cookiejar import CookieJar
from pathlib import Path
from threading import Barrier
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "ReferenceData" / "tests"))
from test_bootstrap import running_backend


PURCHASE = "/api/v1/new-pet-purchases"
SHARED_REFRESH = {"resources": ["newSupply", "marketView", "leaderboard"]}
PRIVATE_REFRESH = {"resources": ["traderPanel"]}


def batch(*entries):
    return {"lines": [{"breed": breed, "quantity": quantity} for breed, quantity in entries]}


@contextmanager
def scenario():
    with tempfile.TemporaryDirectory() as directory:
        database = Path(directory) / "trading-pets.db"
        with running_backend(API_DLL, database) as url:
            yield database, url


class PurchaseTest(unittest.TestCase):
    def request(self, browser, url, path, body=None, raw=None):
        data = raw if raw is not None else json.dumps(body).encode() if body is not None else None
        headers = {"Content-Type": "application/json"} if data is not None else {}
        try:
            method = "POST" if path == PURCHASE or data is not None else "GET"
            response = browser.open(Request(url + path, data=data, headers=headers, method=method), timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            return response.status, json.loads(payload, parse_float=Decimal) if payload else None

    def sign_in(self, url, letter):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        status, _ = self.request(browser, url, "/api/v1/identity/session", {
            "username": f"trader-{letter}", "password": f"pet-{letter}",
        })
        self.assertEqual(status, 200)
        return browser

    def fund(self, database, letter, available, locked=0):
        with closing(sqlite3.connect(database)) as connection, connection:
            connection.execute(
                "UPDATE TraderCashPositions SET AvailableCash = ?, LockedCash = ? WHERE TraderId = ?",
                # Match EF Core's SQLite decimal representation for the concurrency tokens.
                (f"{available}.0", f"{locked}.0", f"trader-{letter}"),
            )

    def state(self, database):
        with closing(sqlite3.connect(database)) as connection:
            cash = {
                trader: (Decimal(available), Decimal(locked))
                for trader, available, locked in connection.execute(
                    "SELECT TraderId, AvailableCash, LockedCash FROM TraderCashPositions"
                )
            }
            stock = dict(connection.execute("SELECT BreedId, Remaining FROM BreedSupply"))
            pets = connection.execute(
                "SELECT Id, BreedId, OwnerId, CreatedAt, Health, Desirability FROM Pets ORDER BY Id"
            ).fetchall()
            return cash, stock, pets

    def stream(self, browser, url):
        response = browser.open(url + "/api/v1/refresh", timeout=5)
        self.assertEqual(response.readline().rstrip(), b": connected")
        self.assertEqual(response.readline().strip(), b"")
        return response

    def assert_refresh(self, stream, expected):
        self.assertEqual(stream.readline().rstrip(), b"event: refresh")
        self.assertEqual(json.loads(stream.readline().removeprefix(b"data: ")), expected)
        self.assertEqual(stream.readline().strip(), b"")

    def test_purchase_rejections_and_refresh_visibility(self):
        with scenario() as (database, url):
            self.fund(database, "a", 300, locked=150)
            self.fund(database, "b", 200)
            a, b = (self.sign_in(url, letter) for letter in "ab")
            with self.stream(a, url) as a_stream, self.stream(b, url) as b_stream:
                status, result = self.request(a, url, PURCHASE, batch(("Labrador", 1), ("Labrador", 1)))
                self.assertEqual(status, 200)
                self.assertEqual((result["totalRetailPrice"], result["availableCash"]), (200, 100))
                self.assertEqual(result["supplies"], [
                    {"breedId": "labrador", "breed": "Labrador", "newSupplyCount": 1},
                ])
                ids = {pet["petId"] for pet in result["pets"]}
                self.assertEqual(len(result["pets"]), 2)
                self.assertEqual(len(ids), 2)
                for pet in result["pets"]:
                    self.assertTrue(pet["petId"])
                    self.assertEqual(pet, {
                        "petId": pet["petId"], "breed": "Labrador", "ageYears": 0, "healthPercent": 100,
                        "desirability": 8, "intrinsicValue": 80, "mostRecentSecondaryMarketTradePrice": None,
                    })

                self.assert_refresh(a_stream, SHARED_REFRESH)
                self.assert_refresh(a_stream, PRIVATE_REFRESH)
                self.assert_refresh(b_stream, SHARED_REFRESH)
                before = self.state(database)
                cash, stock, pets = before
                self.assertEqual(cash["trader-a"], (100, 150))
                self.assertEqual((stock["labrador"], stock["beagle"]), (1, 3))
                self.assertEqual({pet[0] for pet in pets}, ids)
                self.assertTrue(all(pet[1:3] == ("labrador", "trader-a") and pet[3] for pet in pets))
                self.assertTrue(all((Decimal(pet[4]), Decimal(pet[5])) == (100, 8) for pet in pets))

                self.assertEqual(self.request(a, url, PURCHASE, batch(("Beagle", 2))), (409, {
                    "code": "insufficient_available_cash", "availableCash": 100, "totalRetailPrice": 180,
                }))
                self.assertEqual(self.state(database), before)
                shortfalls = [{"breed": "Labrador", "requestedQuantity": 2, "newSupplyCount": 1}]
                self.assertEqual(self.request(b, url, PURCHASE, batch(("Labrador", 1), ("Labrador", 1))), (409, {
                    "code": "insufficient_new_supply", "shortfalls": shortfalls,
                }))
                self.assertEqual(self.state(database), before)
                self.assertEqual(self.request(a, url, PURCHASE, batch(("Labrador", 2))), (409, {
                    "code": "insufficient_new_supply_and_available_cash", "availableCash": 100,
                    "totalRetailPrice": 200, "shortfalls": shortfalls,
                }))
                self.assertEqual(self.state(database), before)
                self.assertEqual(self.request(a, url, PURCHASE, batch(
                    ("Labrador", 2**63 - 1), ("Labrador", 1), ("Beagle", 4),
                )), (409, {
                    "code": "insufficient_new_supply_and_available_cash", "availableCash": 100,
                    "totalRetailPrice": 100 * 2**63 + 360,
                    "shortfalls": [
                        {"breed": "Labrador", "requestedQuantity": 2**63, "newSupplyCount": 1},
                        {"breed": "Beagle", "requestedQuantity": 4, "newSupplyCount": 3},
                    ],
                }))
                self.assertEqual(self.state(database), before)

                status, result = self.request(b, url, PURCHASE, batch(("Labrador", 1), ("Goldfish", 1)))
                self.assertEqual(status, 200)
                self.assertEqual((result["totalRetailPrice"], result["availableCash"]), (105, 95))
                self.assertEqual([pet["intrinsicValue"] for pet in result["pets"]], [80, 2.5])
                self.assert_refresh(b_stream, SHARED_REFRESH)
                self.assert_refresh(b_stream, PRIVATE_REFRESH)
                self.assert_refresh(a_stream, SHARED_REFRESH)
                stock = self.state(database)[1]
                self.assertEqual((stock["labrador"], stock["beagle"], stock["goldfish"]), (0, 3, 2))
                for stream in (a_stream, b_stream):
                    with self.assertRaises(TimeoutError):
                        stream.readline()

    def test_invalid_requests_preserve_state(self):
        with scenario() as (database, url):
            self.fund(database, "a", 300)
            a = self.sign_in(url, "a")
            before = self.state(database)
            self.assertEqual(self.request(build_opener(), url, PURCHASE, batch(("Labrador", 1))), (401, None))
            for body in (
                None, {}, {"lines": None}, batch(), {"lines": [None]}, batch(("Labrador", 0)),
                batch(("Labrador", -1)), batch(("Labrador", 1.5)), batch(("Labrador", "2")),
                batch(("Labrador", 1), ("labrador", 1)),
                {"lines": [{"breed": "Labrador", "quantity": 1, "price": 0}]},
            ):
                with self.subTest(body=body):
                    self.assertEqual(self.request(a, url, PURCHASE, body), (400, {"code": "invalid_request"}))
            self.assertEqual(self.request(a, url, PURCHASE, raw=b'{"lines":'), (400, {"code": "invalid_request"}))
            self.assertEqual(self.request(a, url, PURCHASE, raw=b'{"lines":[],"lines":[]}'),
                             (400, {"code": "invalid_request"}))
            self.assertEqual(self.state(database), before)

    def test_concurrent_requests_cannot_oversell_or_overdraw(self):
        for stock_contention in (True, False):
            with self.subTest(stock_contention=stock_contention), scenario() as (database, url):
                self.fund(database, "a", 300 if stock_contention else 100)
                self.fund(database, "b", 300)
                other = "b" if stock_contention else "a"
                a, b = (self.sign_in(url, letter) for letter in ("a", other))
                gate = Barrier(2)

                def buy(browser, order):
                    gate.wait(timeout=5)
                    return self.request(browser, url, PURCHASE, order)

                quantity = 2 if stock_contention else 1
                other_breed = "Labrador" if stock_contention else "Beagle"
                with ThreadPoolExecutor(max_workers=2) as pool:
                    first = pool.submit(buy, a, batch(("Labrador", quantity)))
                    second = pool.submit(buy, b, batch((other_breed, quantity)))
                    committed, rejected = sorted([first.result(), second.result()], key=lambda response: response[0])

                self.assertEqual(committed[0], 200)
                expected_conflict = "insufficient_new_supply" if stock_contention else "insufficient_available_cash"
                self.assertEqual((rejected[0], rejected[1]["code"]), (409, expected_conflict))
                cash, stock, pets = self.state(database)
                self.assertEqual(len(pets), quantity)
                self.assertEqual(stock["labrador"] + stock["beagle"], 6 - quantity)
                starting_cash = 600 if stock_contention else 400
                self.assertEqual(sum(row[0] for row in cash.values()), starting_cash - committed[1]["totalRetailPrice"])


if __name__ == "__main__":
    API_DLL = Path(sys.argv.pop(1)).resolve(strict=True)
    unittest.main()

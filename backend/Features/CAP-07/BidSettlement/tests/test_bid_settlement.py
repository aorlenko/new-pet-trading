"""Verify secondary-market settlement through the real HTTP and SSE endpoints."""

import json
import re
import sqlite3
import subprocess
import tempfile
import time
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, ExitStack
from datetime import datetime, timezone
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


BACKEND = Path(__file__).resolve().parents[4]
LISTINGS = "/api/v1/listings"
SHARED = {"marketView", "petAnalysis", "petLifecycle", "leaderboard"}


class BidSettlementTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", "--nologo"], cwd=BACKEND, check=True, timeout=120)
        directory = Path(cls.enterClassContext(tempfile.TemporaryDirectory()))
        cls.database = directory / "settlement.db"
        cls.log = directory / "api.log"
        with cls.log.open("wb") as output:
            process = subprocess.Popen([
                "dotnet", str(BACKEND / "bin/Debug/net10.0/TradingPets.Api.dll"),
                "--urls", "http://127.0.0.1:0",
                "--ConnectionStrings:TradingPets", f"Data Source={cls.database}",
            ], cwd=directory, stdout=output, stderr=subprocess.STDOUT)
        cls.addClassCleanup(process.wait, 15)
        cls.addClassCleanup(process.terminate)
        deadline = time.monotonic() + 30
        while process.poll() is None and time.monotonic() < deadline:
            match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)",
                              cls.log.read_text(encoding="utf-8", errors="replace"))
            if match:
                cls.base_url = match[1]
                return
            time.sleep(0.1)
        raise RuntimeError(cls.log.read_text(encoding="utf-8", errors="replace"))

    def setUp(self):
        with closing(sqlite3.connect(self.database)) as database, database:
            for table in ("BidNotices", "PetTradePrices", "Bids", "Listings", "Pets"):
                database.execute(f"DELETE FROM {table}")
            database.execute("UPDATE TraderCashPositions SET AvailableCash='100.0', LockedCash='0.0'")
            database.executemany(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, 'poodle', 'trader-a', ?, '100', '8')",
                [("current", datetime.now(timezone.utc).isoformat(sep=" ")),
                 ("expired", "2000-01-01 00:00:00+00:00")])
        self.traders = {letter: self.sign_in(letter) for letter in "abc"}

    def request(self, browser, path, body=None, method=None):
        headers = {"Content-Type": "application/json"} if body is not None else {}
        data = json.dumps(body).encode() if body is not None else None
        try:
            response = browser.open(Request(self.base_url + path, data=data, headers=headers,
                                            method=method), timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            result = json.loads(payload) if response.headers.get_content_type() == "application/json" else None
            return response.status, result

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        status, _ = self.request(browser, "/api/v1/identity/session",
                                 {"username": f"trader-{trader}", "password": f"pet-{trader}"})
        self.assertEqual(status, 200)
        return browser

    def list_pet(self, trader, pet):
        status, result = self.request(self.traders[trader], LISTINGS, {"petId": pet, "askingPrice": 50})
        self.assertEqual(status, 201, result)
        return result["listingId"]

    def place(self, trader, listing, price):
        status, result = self.request(self.traders[trader], f"{LISTINGS}/{listing}/bids", {"amount": price})
        self.assertEqual(status, 201, result if result else self.api_errors())
        return result["bidId"]

    def api_errors(self):
        return "\n".join(self.log.read_text(encoding="utf-8", errors="replace").splitlines()[-35:])

    def accept(self, trader, bid):
        browser = self.traders[trader] if trader else build_opener()
        return self.request(browser, f"/api/v1/bids/{bid}/accept", method="POST")

    def rows(self, sql, *params):
        with closing(sqlite3.connect(self.database)) as database:
            return database.execute(sql, params).fetchall()

    def cash(self):
        return self.rows("SELECT TraderId, CAST(AvailableCash AS NUMERIC), CAST(LockedCash AS NUMERIC)"
                         " FROM TraderCashPositions ORDER BY TraderId")

    def open_streams(self, stack):
        self.assertEqual(self.request(build_opener(), "/api/v1/refresh")[0], 401)
        streams = {}
        for trader, browser in self.traders.items():
            stream = stack.enter_context(browser.open(self.base_url + "/api/v1/refresh", timeout=10))
            self.assertEqual(stream.readline(), b": connected\n")
            self.assertEqual(stream.readline(), b"\n")
            streams[trader] = stream
        return streams

    def assert_refresh(self, streams, buyer, seller):
        for trader, stream in streams.items():
            self.assertEqual(stream.readline(), b"event: refresh\n")
            line = stream.readline()
            self.assertTrue(line.startswith(b"data: "), line)
            resources = json.loads(line[6:])["resources"]
            expected = SHARED.copy()
            if trader == buyer:
                expected |= {"ownBids", "traderPanel", "notifications"}
            if trader == seller:
                expected |= {"sellerActiveBid", "traderPanel", "notifications"}
            self.assertCountEqual(resources, expected)
            self.assertEqual(stream.readline(), b"\n")

    def test_expired_poodle_settles_once_with_private_notices_and_scoped_refresh(self):
        listing = self.list_pet("a", "expired")
        bid = self.place("b", listing, 50)
        self.assertEqual(self.cash()[:2], [("trader-a", 100, 0), ("trader-b", 50, 50)])
        self.assertEqual(self.accept(None, bid)[0], 401)
        for trader in "bc":
            status, error = self.accept(trader, bid)
            self.assertEqual((status, error["code"]), (404, "bid_not_found"))
        with ExitStack() as stack, ThreadPoolExecutor(max_workers=2) as pool:
            streams = self.open_streams(stack)
            outcomes = [pool.submit(self.accept, "a", bid) for _ in range(2)]
            success, stale = sorted((future.result() for future in outcomes), key=lambda result: result[0])
            self.assertEqual(success, (200, {
                "bidId": bid, "listingId": listing, "petId": "expired",
                "sellerTraderId": "trader-a", "buyerTraderId": "trader-b", "price": 50,
                "mostRecentSecondaryMarketTradePrice": 50,
            }))
            self.assertEqual((stale[0], stale[1]["code"]), (409, "bid_inactive"))
            self.assert_refresh(streams, "b", "a")
        self.assertEqual(self.rows("SELECT Id, OwnerId FROM Pets ORDER BY Id"),
                         [("current", "trader-a"), ("expired", "trader-b")])
        self.assertEqual(self.rows("SELECT IsActive FROM Listings"), [(0,)])
        self.assertEqual(self.rows("SELECT Status FROM Bids"), [("Settled",)])
        self.assertEqual(self.rows("SELECT PetId, CAST(Price AS NUMERIC) FROM PetTradePrices"), [("expired", 50)])
        self.assertEqual(self.cash()[:3], [("trader-a", 150, 0), ("trader-b", 50, 0), ("trader-c", 100, 0)])
        messages = {
            "a": ("Trader B", "You accepted Trader B's $50 bid on your Poodle."),
            "b": ("Trader A", "Trader A accepted your $50 bid on the Poodle."),
        }
        for trader, browser in self.traders.items():
            status, feed = self.request(browser, "/api/v1/me/notifications")
            self.assertEqual(status, 200, feed)
            accepted = [item for item in feed["notifications"] if item["kind"] == "bidAccepted"]
            self.assertEqual(len(accepted), int(trader in messages))
            if trader in messages:
                notice, = accepted
                self.assertEqual((notice["counterparty"], notice["message"]), messages[trader])
                self.assertEqual((notice["pet"], notice["price"]), ({"petId": "expired", "breed": "Poodle"}, 50))
        self.assertEqual(self.request(self.traders["b"], "/api/v1/me/bids"), (200, {"bids": []}))

    def test_resale_replaces_price_and_stale_bid_cannot_settle(self):
        listing = self.list_pet("a", "current")
        stale = self.place("b", listing, 20)
        bid = self.place("c", listing, 25)
        status, error = self.accept("a", stale)
        self.assertEqual((status, error["code"]), (409, "bid_inactive"))
        self.assertEqual(self.cash()[:3], [("trader-a", 100, 0), ("trader-b", 100, 0), ("trader-c", 75, 25)])
        self.assertEqual(self.accept("a", bid)[0], 200)

        resale = self.list_pet("c", "current")
        free_bid = self.place("a", resale, 0)
        balances = self.cash()
        with ExitStack() as stack:
            streams = self.open_streams(stack)
            self.assertEqual(self.accept("c", free_bid)[0], 200)
            self.assert_refresh(streams, "a", "c")
        self.assertEqual(self.cash(), balances)
        self.assertEqual(self.rows("SELECT PetId, CAST(Price AS NUMERIC) FROM PetTradePrices"), [("current", 0)])
        self.assertEqual(self.rows("SELECT OwnerId FROM Pets WHERE Id = ?", "current"), [("trader-a",)])

    def test_failed_notice_write_rolls_back_settlement(self):
        listing = self.list_pet("a", "current")
        bid = self.place("b", listing, 50)
        balances = self.cash()
        with ExitStack() as stack:
            streams = self.open_streams(stack)
            with closing(sqlite3.connect(self.database)) as database, database:
                database.execute(
                    "CREATE TRIGGER FailAcceptance BEFORE INSERT ON BidNotices WHEN NEW.Kind='bidAccepted'"
                    " BEGIN SELECT RAISE(ABORT, 'test notice failure'); END")
            try:
                self.assertEqual(self.accept("a", bid)[0], 500)
                self.assertEqual(self.rows("SELECT IsActive FROM Listings"), [(1,)])
                self.assertEqual(self.rows("SELECT Status FROM Bids"), [("Active",)])
                self.assertEqual(self.rows("SELECT OwnerId FROM Pets WHERE Id = ?", "current"), [("trader-a",)])
                self.assertEqual(self.rows("SELECT Price FROM PetTradePrices"), [])
                self.assertEqual(self.cash(), balances)
                self.assertEqual(self.rows("SELECT Kind FROM BidNotices WHERE Kind='bidAccepted'"), [])
            finally:
                with closing(sqlite3.connect(self.database)) as database, database:
                    database.execute("DROP TRIGGER FailAcceptance")
            self.assertEqual(self.accept("a", bid)[0], 200)
            self.assert_refresh(streams, "b", "a")


if __name__ == "__main__":
    unittest.main()

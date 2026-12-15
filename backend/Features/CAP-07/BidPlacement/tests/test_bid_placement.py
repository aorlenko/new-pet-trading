"""Verify bid placement against the migrated API and a disposable SQLite database."""

import json
import re
import shutil
import sqlite3
import subprocess
import tempfile
import time
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


FIXTURE = Path(__file__).with_name("BidPlacementScenario.cs.txt")
BACKEND = FIXTURE.resolve().parents[4]
LISTINGS = "/api/v1/listings"


class BidPlacementTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        directory = Path(temp.name)
        source = directory / "backend"
        shutil.copytree(BACKEND, source, ignore=shutil.ignore_patterns(
            "bin", "obj", "*.db*", "*.sqlite*", "__pycache__"))
        shutil.copyfile(FIXTURE, source / "BidPlacementScenario.cs")
        subprocess.run(["dotnet", "build", "--nologo"], cwd=source, check=True, timeout=120)
        cls.database = directory / "bids.db"
        log_path = cls.log_path = directory / "api.log"
        with log_path.open("wb") as log:
            process = subprocess.Popen([
                "dotnet", str(source / "bin/Debug/net10.0/TradingPets.Api.dll"),
                "--urls", "http://127.0.0.1:0",
                "--ConnectionStrings:TradingPets", f"Data Source={cls.database}",
            ], cwd=directory, stdout=log, stderr=subprocess.STDOUT)
        cls.addClassCleanup(cls.stop_app, process)
        deadline = time.monotonic() + 30
        while process.poll() is None and time.monotonic() < deadline:
            match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)",
                              log_path.read_text(encoding="utf-8", errors="replace"))
            if match:
                cls.base_url = match[1]
                break
            time.sleep(0.1)
        else:
            raise RuntimeError(log_path.read_text(encoding="utf-8", errors="replace"))

    @staticmethod
    def stop_app(process):
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=10)

    def setUp(self):
        with closing(sqlite3.connect(self.database)) as database, database:
            for table in ("BidNotices", "Bids", "Listings", "Pets"):
                database.execute(f"DELETE FROM {table}")
            database.execute("UPDATE TraderCashPositions SET AvailableCash='100.0', LockedCash='0.0'")
            database.executemany(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, 'bulldog', ?, '2000-01-01 00:00:00+00:00', '100', '9')",
                [(pet, "trader-a") for pet in ("first", "second", "third")])
        self.traders = {letter: self.sign_in(letter) for letter in "abc"}
        self.listings = {pet: self.list_pet(pet) for pet in ("first", "second", "third")}
        self.refresh()

    def request(self, browser, path, body=None, raw=None):
        data = json.dumps(body).encode() if body is not None else raw
        headers = {"Content-Type": "application/json"} if data is not None else {}
        try:
            response = browser.open(Request(self.base_url + path, data=data, headers=headers), timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            if response.status >= 500:
                log = self.log_path.read_text(encoding="utf-8", errors="replace")
                self.fail("\n".join(log.splitlines()[-35:]))
            return response.status, json.loads(payload) if payload else None

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        status, _ = self.request(browser, "/api/v1/identity/session",
                                 {"username": f"trader-{trader}", "password": f"pet-{trader}"})
        self.assertEqual(status, 200)
        return browser

    def list_pet(self, pet):
        status, listing = self.request(self.traders["a"], LISTINGS, {"petId": pet, "askingPrice": 50})
        self.assertEqual(status, 201)
        return listing["listingId"]

    def place(self, trader, pet, amount):
        return self.request(self.traders[trader], f"{LISTINGS}/{self.listings[pet]}/bids", {"amount": amount})

    def own(self, trader):
        status, response = self.request(self.traders[trader], "/api/v1/me/bids")
        self.assertEqual(status, 200)
        return response["bids"]

    def active(self, trader, pet):
        return self.request(self.traders[trader], f"{LISTINGS}/{self.listings[pet]}/active-bid")

    def feed(self, trader):
        status, response = self.request(self.traders[trader], "/api/v1/me/notifications")
        self.assertEqual(status, 200)
        return response["notifications"]

    def cash(self, trader):
        with closing(sqlite3.connect(self.database)) as database:
            return tuple(map(float, database.execute(
                "SELECT AvailableCash, LockedCash FROM TraderCashPositions WHERE TraderId = ?",
                (f"trader-{trader}",)).fetchone()))

    def refresh(self):
        status, calls = self.request(build_opener(), "/test/refresh")
        self.assertEqual(status, 200)
        return calls

    def test_priority_cash_privacy_and_notices(self):
        self.assertEqual(self.active("a", "first"), (204, None))
        self.assertEqual(self.active("b", "first")[0], 404)
        self.assertEqual(self.request(build_opener(), "/api/v1/me/bids")[0], 401)
        self.assertEqual(self.own("c"), [])
        self.assertEqual(self.place("a", "first", 55)[0], 403)
        for raw in (b"{}", b'{"amount":"55"}', b'{"amount":-1}', b'{"amount":1,"buyerId":"trader-a"}'):
            status, error = self.request(self.traders["b"], f"{LISTINGS}/{self.listings['first']}/bids", raw=raw)
            self.assertEqual((status, error["code"]), (400, "invalid_request"))
        status, initial = self.place("b", "first", 55)
        self.assertEqual((status, initial["status"], self.cash("b")), (201, "active", (45, 55)))
        self.assertEqual(self.refresh(), [{
            "trader-a": ["Leaderboard", "Notifications", "SellerActiveBid"],
            "trader-b": ["Leaderboard", "Notifications", "OwnBids", "TraderPanel"],
            "trader-c": ["Leaderboard"],
        }])
        status, error = self.place("c", "first", 55)
        self.assertEqual((status, error["code"]), (409, "equal_to_active_bid"))
        self.assertEqual(self.own("c"), [])
        self.assertEqual(self.feed("c"), [])
        self.assertEqual(self.refresh(), [])
        status, lower = self.place("c", "first", 52)
        self.assertEqual((status, lower["status"], lower["reason"]), (201, "rejected", "below active bid"))
        self.assertEqual(self.cash("c"), (100, 0))
        self.assertEqual(self.active("a", "first")[1]["bidId"], initial["bidId"])
        self.assertEqual(self.refresh(), [{
            "trader-a": [], "trader-b": [], "trader-c": ["Notifications", "OwnBids"],
        }])
        status, replacement = self.place("c", "first", 60)
        self.assertEqual((status, replacement["status"]), (201, "active"))
        self.assertEqual(self.cash("b"), (100, 0))
        self.assertEqual(self.cash("c"), (40, 60))
        self.assertEqual(self.refresh(), [{
            "trader-a": ["Leaderboard", "Notifications", "SellerActiveBid"],
            "trader-b": ["Leaderboard", "Notifications", "OwnBids", "TraderPanel"],
            "trader-c": ["Leaderboard", "Notifications", "OwnBids", "TraderPanel"],
        }])
        self.assertEqual(self.own("a"), [])
        self.assertEqual(self.own("b"), [dict(initial, status="outbid")])
        self.assertCountEqual([row["bidId"] for row in self.own("c")], [lower["bidId"], replacement["bidId"]])
        status, seller_bid = self.active("a", "first")
        self.assertEqual((status, seller_bid["bidId"], seller_bid["buyerTraderName"]),
                         (200, replacement["bidId"], "Trader C"))
        self.assertEqual(self.active("c", "first")[0], 404)
        for trader, kind, price, counterparty in (
            ("a", "bidReceived", 60, "Trader C"),
            ("b", "bidOutbid", 55, "Trader C"),
            ("c", "bidHighest", 60, "Trader A"),
        ):
            notice = self.feed(trader)[-1]
            self.assertEqual((notice["kind"], notice["price"], notice["counterparty"], notice["pet"]["petId"]),
                             (kind, price, counterparty, "first"))

    def test_cash_boundary_and_multiple_locks(self):
        self.assertEqual(self.place("c", "first", 35)[0], 201)
        self.refresh()
        status, rejection = self.place("c", "second", 66)
        self.assertEqual((status, rejection["code"], rejection["bid"]["reason"]),
                         (422, "insufficient_available_cash", "insufficient available cash"))
        self.assertIn(rejection["bid"], self.own("c"))
        self.assertEqual(self.feed("c")[-1]["kind"], "bidRejected")
        self.assertEqual(self.refresh(), [{
            "trader-a": [], "trader-b": [], "trader-c": ["Notifications", "OwnBids"],
        }])
        self.assertEqual(self.cash("c"), (65, 35))
        self.assertEqual(self.active("a", "second"), (204, None))
        status, active = self.place("c", "second", 65)
        self.assertEqual((status, active["status"], self.cash("c")), (201, "active", (0, 100)))
        self.refresh()
        self.assertEqual(self.place("c", "third", 0)[0], 201)
        self.assertEqual(self.cash("c"), (0, 100))
        self.assertEqual(self.refresh(), [{
            "trader-a": ["Notifications", "SellerActiveBid"],
            "trader-b": [],
            "trader-c": ["Notifications", "OwnBids"],
        }])

    def test_concurrent_bids_leave_one_active_and_consistent_locks(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            left = pool.submit(self.place, "b", "first", 55)
            right = pool.submit(self.place, "c", "first", 60)
            self.assertEqual(left.result()[0], 201)
            self.assertEqual(right.result()[0], 201)
        self.assertEqual(self.active("a", "first")[1]["amount"], 60)
        self.assertIn(self.own("b")[0]["status"], ("outbid", "rejected"))
        self.assertEqual(self.cash("b"), (100, 0))
        self.assertEqual(self.cash("c"), (40, 60))

    def test_batch_validation_has_no_side_effects_and_application_is_atomic(self):
        self.assertEqual(self.place("b", "second", 40)[0], 201)
        self.refresh()

        def batch(first, second):
            return self.request(build_opener(), "/test/batch", [
                {"listingId": self.listings["first"], "amount": first},
                {"listingId": self.listings["second"], "amount": second},
            ])

        for first, second, expected in ((50, 39, 409), (50, 40, 409), (60, 41, 422)):
            status, error = batch(first, second)
            self.assertEqual(status, expected)
            self.assertEqual(error["bidIndex"], 1 if expected == 409 else None)
            self.assertEqual(self.own("c"), [])
            self.assertEqual(self.cash("b"), (60, 40))
            self.assertEqual(self.cash("c"), (100, 0))
            self.assertEqual(self.refresh(), [])
        status, ids = batch(50, 50)
        self.assertEqual(status, 200)
        self.assertEqual(ids, [self.active("a", pet)[1]["bidId"] for pet in ("first", "second")])
        self.assertEqual(self.cash("b"), (100, 0))
        self.assertEqual(self.cash("c"), (0, 100))

    def test_release_joins_delisting_or_settlement_and_rolls_back(self):
        _, initial = self.place("b", "first", 40)
        route = f"/test/release/{self.listings['first']}"
        browser = build_opener()
        self.assertEqual(self.request(browser, route + "/Rejected?commit=true&close=true&expectedBidId=stale", {})[0], 404)
        self.assertEqual(self.request(browser, route + "/Rejected?commit=false&close=true", {})[0], 200)
        self.assertEqual(self.cash("b"), (60, 40))
        self.assertEqual(self.active("a", "first")[1]["bidId"], initial["bidId"])
        self.assertEqual(self.request(browser, route + "/Rejected?commit=true&close=true", {})[0], 200)
        self.assertEqual(self.cash("b"), (100, 0))
        self.assertEqual(self.own("b"), [dict(initial, status="rejected", reason="listing withdrawn")])
        self.assertEqual(self.active("a", "first")[0], 409)
        self.assertEqual(self.active("c", "first")[0], 404)
        self.assertEqual(self.place("b", "second", 45)[0], 201)
        route = f"/test/release/{self.listings['second']}/Settled?commit=true&close=true"
        self.assertEqual(self.request(browser, route, {})[0], 200)
        self.assertEqual(self.cash("b"), (55, 0))
        self.assertEqual(self.cash("a"), (145, 0))
        self.assertEqual(len(self.own("b")), 1)


if __name__ == "__main__":
    unittest.main()

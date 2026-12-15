"""Verify listing withdrawal against the migrated HTTP API and disposable SQLite state."""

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
from decimal import Decimal
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


FIXTURE = Path(__file__).with_name("WithdrawalScenario.cs.txt")
BACKEND = FIXTURE.resolve().parents[4]
LISTINGS = "/api/v1/listings"
LIFECYCLE = "/api/v1/pets/pet-1/lifecycle"


class ListingWithdrawalTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        directory = Path(temp.name)
        source = directory / "backend"
        shutil.copytree(BACKEND, source, ignore=shutil.ignore_patterns(
            "bin", "obj", "*.db*", "*.sqlite*", "__pycache__"))
        shutil.copyfile(FIXTURE, source / "WithdrawalScenario.cs")
        subprocess.run(["dotnet", "build", "--nologo"], cwd=source, check=True, timeout=120)
        cls.database = directory / "withdrawal.db"
        cls.log_path = directory / "api.log"
        with cls.log_path.open("wb") as log:
            process = subprocess.Popen([
                "dotnet", str(source / "bin/Debug/net10.0/TradingPets.Api.dll"),
                "--urls", "http://127.0.0.1:0",
                "--ConnectionStrings:TradingPets", f"Data Source={cls.database}",
            ], cwd=directory, stdout=log, stderr=subprocess.STDOUT)
        cls.addClassCleanup(cls.stop_app, process)
        deadline = time.monotonic() + 30
        while process.poll() is None and time.monotonic() < deadline:
            match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", cls.read_log())
            if match:
                cls.base_url = match[1]
                return
            time.sleep(0.1)
        raise RuntimeError(cls.read_log())

    @classmethod
    def read_log(cls):
        return cls.log_path.read_text(encoding="utf-8", errors="replace")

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
                " VALUES (?, 'poodle', 'trader-a', '2000-01-01 00:00:00+00:00', '100', '9')",
                [("pet-1",), ("pet-2",)])
        self.traders = {letter: self.sign_in(letter) for letter in "abc"}
        self.listing = self.list_pet("pet-1", 50)
        self.refresh()

    def request(self, trader, path, *, method="GET", body=None, allow_500=False):
        data = json.dumps(body).encode() if body is not None else None
        headers = {"Content-Type": "application/json"} if data is not None else {}
        browser = self.traders[trader] if trader else build_opener()
        return self.send(browser, path, method, data, headers, allow_500)

    def send(self, browser, path, method, data, headers, allow_500=False):
        try:
            response = browser.open(Request(self.base_url + path, data=data, headers=headers, method=method), timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            if response.status >= 500:
                if allow_500:
                    return response.status, None
                self.fail("\n".join(self.read_log().splitlines()[-35:]))
            return response.status, json.loads(payload) if payload else None

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        credentials = json.dumps({"username": f"trader-{trader}", "password": f"pet-{trader}"}).encode()
        self.assertEqual(self.send(browser, "/api/v1/identity/session", "POST", credentials,
                                   {"Content-Type": "application/json"})[0], 200)
        return browser

    def list_pet(self, pet, price):
        status, listing = self.request("a", LISTINGS, method="POST", body={"petId": pet, "askingPrice": price})
        self.assertEqual(status, 201)
        return listing["listingId"]

    def place(self, amount, listing=None):
        status, bid = self.request("b", f"{LISTINGS}/{listing or self.listing}/bids",
                                   method="POST", body={"amount": amount})
        self.assertEqual((status, bid["status"]), (201, "active"))
        return bid["bidId"]

    def withdraw(self, trader="a", listing=None, **options):
        return self.request(trader, f"{LISTINGS}/{listing or self.listing}/withdraw", method="POST", **options)

    def query(self, sql, *args):
        with closing(sqlite3.connect(self.database)) as database:
            return database.execute(sql, args).fetchall()

    def cash(self, trader="b"):
        (position,) = self.query("SELECT AvailableCash, LockedCash FROM TraderCashPositions WHERE TraderId = ?",
                                 f"trader-{trader}")
        return tuple(map(Decimal, position))

    def refresh(self):
        status, signals = self.request(None, "/test/refresh")
        self.assertEqual(status, 200)
        return signals

    def test_seller_withdraws_and_relists_poodle(self):
        bid_id = self.place(40)
        self.assertEqual(self.cash(), (60, 40))
        self.assertEqual(self.request("c", LIFECYCLE)[0], 200)
        self.refresh()
        for trader, listing, expected in [
                (None, self.listing, (401, None)),
                ("b", self.listing, (403, "listing_not_yours")),
                ("c", self.listing, (403, "listing_not_yours")),
                ("a", "missing", (404, "listing_not_found")),
                ("a", "%20", (400, "invalid_listing_id"))]:
            with self.subTest(trader=trader, listing=listing):
                status, error = self.withdraw(trader, listing)
                self.assertEqual((status, error and error["code"]), expected)
        status, error = self.request("a", LISTINGS, method="POST", body={"petId": "pet-1", "askingPrice": 65})
        self.assertEqual((status, error["code"]), (409, "listing_already_active"))
        self.assertEqual(self.cash(), (60, 40))
        self.assertEqual(self.refresh(), [])

        self.assertEqual(self.withdraw(), (200, {"listingId": self.listing, "petId": "pet-1", "status": "withdrawn"}))
        self.assertEqual(self.query("SELECT OwnerId FROM Pets WHERE Id = 'pet-1'"), [("trader-a",)])
        self.assertEqual(self.query("SELECT IsActive FROM Listings WHERE ListingId = ?", self.listing), [(0,)])
        self.assertEqual(self.cash(), (100, 0))
        self.assertEqual(self.cash("a"), (100, 0))
        self.assertEqual(self.request("a", LIFECYCLE)[0], 200)
        self.assertEqual(self.request("c", LIFECYCLE)[0], 404)
        _, response = self.request("b", "/api/v1/me/bids")
        self.assertEqual(response["bids"], [{"bidId": bid_id, "listingId": self.listing, "petId": "pet-1",
                                           "amount": 40, "status": "rejected", "reason": "listing withdrawn"}])
        notice = ("trader-b", "Your $40 bid on the Poodle was rejected because Trader A withdrew the listing.")
        rejected = "SELECT RecipientId, Message FROM BidNotices WHERE Kind = 'bidRejected'"
        self.assertEqual(self.query(rejected), [notice])
        _, feed = self.request("b", "/api/v1/me/notifications")
        self.assertIn(notice[1], [item["message"] for item in feed["notifications"]])
        self.assertEqual(self.refresh(), [{
            "trader-a": ["leaderboard", "marketView", "petAnalysis", "sellerActiveBid", "traderPanel"],
            "trader-b": ["leaderboard", "marketView", "notifications", "ownBids", "petAnalysis",
                         "petLifecycle", "traderPanel"],
            "trader-c": ["leaderboard", "marketView", "petAnalysis", "petLifecycle"],
        }])

        relisted = self.list_pet("pet-1", 65)
        self.assertNotEqual(relisted, self.listing)
        self.refresh()
        status, error = self.withdraw()
        self.assertEqual((status, error["code"]), (409, "listing_not_active"))
        self.assertEqual(self.query("SELECT ListingId FROM Listings WHERE PetId = 'pet-1' AND IsActive = 1"),
                         [(relisted,)])
        self.assertEqual(self.query("SELECT COUNT(*) FROM Bids WHERE ListingId = ?", relisted), [(0,)])
        self.assertEqual(self.cash(), (100, 0))
        self.assertEqual(self.query(rejected), [notice])
        self.assertEqual(self.refresh(), [])

    def test_withdrawal_without_bid_only_closes_listing(self):
        self.assertEqual(self.withdraw()[0], 200)
        self.assertEqual(self.cash(), (100, 0))
        self.assertEqual(self.query("SELECT COUNT(*) FROM BidNotices"), [(0,)])
        self.assertEqual(self.query("SELECT COUNT(*) FROM Bids"), [(0,)])
        self.assertEqual(self.refresh(), [{
            "trader-a": ["marketView", "petAnalysis", "sellerActiveBid", "traderPanel"],
            "trader-b": ["marketView", "petAnalysis", "petLifecycle"],
            "trader-c": ["marketView", "petAnalysis", "petLifecycle"],
        }])

    def test_notice_failure_rolls_back_and_retry_releases_only_this_bid(self):
        bid_id = self.place(40)
        other = self.place(15, self.list_pet("pet-2", 30))
        self.refresh()
        with closing(sqlite3.connect(self.database)) as database, database:
            database.execute("CREATE TRIGGER reject_notice BEFORE INSERT ON BidNotices"
                             " WHEN NEW.Kind = 'bidRejected' BEGIN SELECT RAISE(ABORT, 'test failure'); END")
        try:
            self.assertEqual(self.withdraw(allow_500=True)[0], 500)
            self.assertEqual(self.query("SELECT IsActive FROM Listings WHERE ListingId = ?", self.listing), [(1,)])
            self.assertEqual(self.query("SELECT Status, Reason FROM Bids WHERE BidId = ?", bid_id), [("Active", None)])
            self.assertEqual(self.cash(), (45, 55))
            self.assertEqual(self.query("SELECT COUNT(*) FROM BidNotices WHERE Kind = 'bidRejected'"), [(0,)])
            self.assertEqual(self.refresh(), [])
        finally:
            with closing(sqlite3.connect(self.database)) as database, database:
                database.execute("DROP TRIGGER reject_notice")
        self.assertEqual(self.withdraw()[0], 200)
        self.assertEqual(self.cash(), (85, 15))
        self.assertEqual(self.query("SELECT Status FROM Bids WHERE BidId = ?", other), [("Active",)])

    def test_concurrent_withdrawals_have_one_effect_with_zero_bid_on_expired_pet(self):
        self.place(0)
        self.refresh()
        with ThreadPoolExecutor(max_workers=2) as executor:
            statuses = sorted(executor.map(lambda _: self.withdraw()[0], range(2)))
        self.assertEqual(statuses, [200, 409])
        self.assertEqual(self.cash(), (100, 0))
        self.assertEqual(self.query("SELECT COUNT(*) FROM BidNotices WHERE Kind = 'bidRejected'"), [(1,)])
        (signals,) = self.refresh()
        self.assertTrue(all("leaderboard" not in selectors for selectors in signals.values()))

    def test_leaderboard_uses_last_settled_price_instead_of_intrinsic_value(self):
        with closing(sqlite3.connect(self.database)) as database, database:
            database.executemany(
                "INSERT INTO Listings (ListingId, PetId, SellerId, AskingPrice, ListedAt, IsActive)"
                " VALUES (?, 'pet-1', ?, ?, ?, 0)",
                [("earlier-listing", "trader-a", "30", 1), ("latest-listing", "trader-c", "40", 2)])
            database.executemany(
                "INSERT INTO Bids (BidId, ListingId, PetId, BuyerId, Amount, Status)"
                " VALUES (?, ?, 'pet-1', ?, ?, 'Settled')",
                [("earlier-bid", "earlier-listing", "trader-c", "30"),
                 ("latest-bid", "latest-listing", "trader-a", "40")])
        self.place(40)
        self.refresh()
        self.assertEqual(self.withdraw()[0], 200)
        (signals,) = self.refresh()
        self.assertTrue(all("leaderboard" not in selectors for selectors in signals.values()))


if __name__ == "__main__":
    unittest.main()

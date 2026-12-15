"""Exercise the real API, migrated SQLite store, and authenticated SSE streams."""

import json
import re
import sqlite3
import subprocess
import tempfile
import time
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack, closing
from decimal import Decimal
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


BACKEND = Path(__file__).resolve().parents[4]
PUBLIC_REFRESH = {"marketView", "petAnalysis", "leaderboard"}


class BidDecisionsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        directory = Path(cls.enterClassContext(tempfile.TemporaryDirectory()))
        cls.database = directory / "decisions.db"
        log_path = cls.log_path = directory / "api.log"
        with log_path.open("wb") as log:
            process = subprocess.Popen([
                "dotnet", str(BACKEND / "bin/Debug/net10.0/TradingPets.Api.dll"),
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
                return
            time.sleep(0.1)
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
                " VALUES (?, 'bengal', 'trader-a', '2000-01-01 00:00:00+00:00', '100', '9')",
                [("bengal-one",), ("bengal-two",)],
            )
        self.traders = {trader: self.sign_in(trader) for trader in "abc"}
        self.listings = {}
        for pet in ("bengal-one", "bengal-two"):
            status, listing = self.request(self.traders["a"], "/api/v1/listings",
                                           {"petId": pet, "askingPrice": 50})
            self.assertEqual(status, 201)
            self.listings[pet] = listing["listingId"]

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        status, _ = self.request(browser, "/api/v1/identity/session",
                                 {"username": f"trader-{trader}", "password": f"pet-{trader}"})
        self.assertEqual(status, 200)
        return browser

    def request(self, browser, path, body=None, *, method=None):
        data = json.dumps(body).encode() if body is not None else None
        headers = {"Content-Type": "application/json"} if data is not None else {}
        try:
            response = browser.open(Request(self.base_url + path, data=data, headers=headers,
                                            method=method), timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            if response.status >= 500:
                lines = self.log_path.read_text(encoding="utf-8", errors="replace").splitlines()
                self.fail("\n".join(line for line in lines if "Exception:" in line)[-2000:])
            return response.status, json.loads(payload) if payload else None

    def place(self, trader, amount, pet="bengal-one"):
        status, bid = self.request(self.traders[trader], f"/api/v1/listings/{self.listings[pet]}/bids",
                                   {"amount": amount})
        self.assertEqual(status, 201)
        self.assertEqual(bid["status"], "active")
        return bid

    def action(self, trader, bid, action):
        browser = self.traders[trader] if trader else build_opener()
        return self.request(browser, f"/api/v1/bids/{bid['bidId']}/{action}", method="POST")

    def read_rows(self, sql, *params):
        with closing(sqlite3.connect(self.database)) as database:
            return database.execute(sql, params).fetchall()

    def cash(self, trader):
        row, = self.read_rows("SELECT AvailableCash, LockedCash FROM TraderCashPositions WHERE TraderId = ?",
                              f"trader-{trader}")
        return tuple(map(Decimal, row))

    def feed(self, trader):
        status, payload = self.request(self.traders[trader], "/api/v1/me/notifications")
        self.assertEqual(status, 200)
        return payload["notifications"]

    def check_notice(self, recipient, kind, other, amount, before):
        notices = self.feed(recipient)
        self.assertEqual(len(notices), len(before) + 1)
        notice, = [item for item in notices if item["kind"] == kind]
        self.assertEqual(notice["counterparty"], other)
        self.assertEqual(notice["pet"], {"petId": "bengal-one", "breed": "Bengal"})
        self.assertEqual(notice["price"], amount)
        for text in (other, "Bengal", f"${amount}"):
            self.assertIn(text, notice["message"])

    def subscribe(self, stack):
        streams = {}
        for trader, browser in self.traders.items():
            stream = stack.enter_context(browser.open(self.base_url + "/api/v1/refresh", timeout=10))
            self.assertEqual(stream.readline(), b": connected\n")
            self.assertEqual(stream.readline(), b"\n")
            streams[trader] = stream
        return streams

    def check_frames(self, streams, **private):
        for trader, stream in streams.items():
            self.assertEqual(stream.readline(), b"event: refresh\n")
            self.assertEqual(set(json.loads(stream.readline().removeprefix(b"data: "))["resources"]),
                             PUBLIC_REFRESH | private.get(trader, set()))
            self.assertEqual(stream.readline(), b"\n")

    def check_persisted_decision(self, buyer, bid, status):
        self.assertEqual(self.read_rows("SELECT Status FROM Bids WHERE BidId = ?", bid["bidId"]),
                         [(status.capitalize(),)])
        code, result = self.request(self.traders[buyer], "/api/v1/me/bids")
        self.assertEqual(code, 200)
        self.assertIn(dict(bid, status=status), result["bids"])
        self.assertEqual(self.read_rows("SELECT OwnerId FROM Pets WHERE Id = ?", bid["petId"]), [("trader-a",)])
        self.assertEqual(self.read_rows("SELECT IsActive FROM Listings WHERE ListingId = ?", bid["listingId"]), [(1,)])
        self.assertEqual(self.request(self.traders["a"], f"/api/v1/listings/{bid['listingId']}/active-bid"),
                         (204, None))

    def expired_never_traded_value(self, pet):
        status, lifecycle = self.request(self.traders["a"], f"/api/v1/pets/{pet}/lifecycle")
        self.assertEqual(status, 200)
        self.assertTrue(lifecycle["expired"])
        self.assertEqual(lifecycle["intrinsicValue"], 0)
        self.assertEqual(self.read_rows("SELECT BidId FROM Bids WHERE PetId = ? AND Status = 'Settled'", pet), [])
        # CAP04-BE-01 owns the portfolio projection. Verify its stored inputs for BR-TRD-15.
        active = self.read_rows("SELECT Amount FROM Bids WHERE PetId = ? AND Status = 'Active'", pet)
        return Decimal(active[0][0]) if active else Decimal(0)

    def test_withdraw_expired_pet_releases_exact_lock_and_notifies_seller(self):
        self.place("c", 7.25, "bengal-two")
        bid = self.place("c", 12)
        self.assertEqual(self.expired_never_traded_value(bid["petId"]), 12)
        self.assertEqual(self.cash("c"), (Decimal("80.75"), Decimal("19.25")))
        seller, buyer, outsider = (self.feed(trader) for trader in "acb")
        with ExitStack() as stack:
            streams = self.subscribe(stack)
            self.assertEqual(self.action("c", bid, "withdraw"), (200, dict(bid, status="withdrawn")))
            self.check_frames(streams, a={"sellerActiveBid", "traderPanel", "notifications"},
                              c={"ownBids", "traderPanel"})
        status, error = self.action("c", bid, "withdraw")
        self.assertEqual((status, error["code"]), (409, "bid_inactive"))
        self.assertEqual(self.expired_never_traded_value(bid["petId"]), 0)
        self.assertEqual(self.cash("c"), (Decimal("92.75"), Decimal("7.25")))
        self.check_persisted_decision("c", bid, "withdrawn")
        self.check_notice("a", "bidWithdrawn", "Trader C", 12, seller)
        self.assertEqual((self.feed("c"), self.feed("b")), (buyer, outsider))

    def test_reject_authorization_stale_conflict_and_buyer_notice(self):
        old = self.place("b", 12)
        bid = self.place("c", 24.50)
        before = {trader: self.feed(trader) for trader in "abc"}
        with ExitStack() as stack:
            streams = self.subscribe(stack)
            for action, unauthorized in (("withdraw", "a"), ("reject", "c")):
                status, error = self.action(None, bid, action)
                self.assertEqual((status, error["code"]), (401, "trader_credentials_required"))
                for trader, target in ((unauthorized, bid), ("b", dict(bid, bidId="missing"))):
                    status, error = self.action(trader, target, action)
                    self.assertEqual((status, error["code"]), (404, "bid_not_found"))
            for trader, action in (("b", "withdraw"), ("a", "reject")):
                status, error = self.action(trader, old, action)
                self.assertEqual((status, error["code"]), (409, "bid_inactive"))
            self.assertEqual(self.cash("c"), (Decimal("75.50"), Decimal("24.50")))
            self.assertEqual(self.action("a", bid, "reject"), (204, None))
            self.check_frames(streams, a={"sellerActiveBid", "traderPanel"},
                              c={"ownBids", "traderPanel", "notifications"})
        status, error = self.action("a", bid, "reject")
        self.assertEqual((status, error["code"]), (409, "bid_inactive"))
        self.assertEqual(self.cash("c"), (100, 0))
        self.check_persisted_decision("c", bid, "rejected")
        self.check_notice("c", "bidRejected", "Trader A", 24.5, before["c"])
        self.assertEqual((self.feed("a"), self.feed("b")), (before["a"], before["b"]))

    def test_concurrent_decisions_save_one_outcome_and_one_notice(self):
        bid = self.place("c", 12)
        with ThreadPoolExecutor(max_workers=2) as pool:
            withdraw = pool.submit(self.action, "c", bid, "withdraw")
            reject = pool.submit(self.action, "a", bid, "reject")
            outcomes = (withdraw.result()[0], reject.result()[0])
        self.assertIn(outcomes, ((200, 409), (409, 204)))
        self.assertEqual(self.cash("c"), (100, 0))
        self.assertEqual(self.read_rows("SELECT COUNT(*) FROM BidNotices WHERE Kind IN ('bidWithdrawn', 'bidRejected')"),
                         [(1,)])
        self.check_persisted_decision("c", bid, "withdrawn" if outcomes[0] == 200 else "rejected")


if __name__ == "__main__":
    unittest.main()

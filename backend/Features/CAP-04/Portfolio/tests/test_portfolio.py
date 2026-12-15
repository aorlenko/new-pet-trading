"""Verify the private Trader panel against a disposable SQLite market."""

import json
import re
import sqlite3
import subprocess
import tempfile
import time
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from datetime import datetime, timezone
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


BACKEND = Path(__file__).resolve().parents[4]
PANEL = "/api/v1/me/trader-panel"
LISTINGS = "/api/v1/listings"
EXPIRED = "2000-01-01 00:00:00+00:00"


class PortfolioTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", "--nologo"], cwd=BACKEND, check=True, timeout=120)
        directory = Path(cls.enterClassContext(tempfile.TemporaryDirectory()))
        cls.database = directory / "portfolio.db"
        cls.log = directory / "api.log"
        log = cls.log
        with log.open("wb") as output:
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
                              log.read_text(encoding="utf-8", errors="replace"))
            if match:
                cls.base_url = match[1]
                return
            time.sleep(0.1)
        raise RuntimeError(log.read_text(encoding="utf-8", errors="replace"))

    def setUp(self):
        with closing(sqlite3.connect(self.database)) as database, database:
            for table in ("BidNotices", "PetTradePrices", "Bids", "Listings", "Pets"):
                database.execute(f"DELETE FROM {table}")
            database.execute("UPDATE TraderCashPositions SET AvailableCash='100.0', LockedCash='0.0'")
        self.traders = {letter: self.sign_in(letter) for letter in "ab"}

    def request(self, browser, path, status=200, body=None, method=None):
        headers = {"Content-Type": "application/json"} if body is not None else {}
        data = json.dumps(body).encode() if body is not None else None
        try:
            response = browser.open(Request(self.base_url + path, data=data, headers=headers,
                                            method=method), timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            if response.status != status:
                details = self.log.read_text(encoding="utf-8", errors="replace").splitlines()[-35:]
                self.fail(f"{path}: expected {status}, got {response.status}\n" + "\n".join(details))
            if path.startswith(PANEL):
                self.assertEqual(response.headers["Cache-Control"], "private, no-store")
            return json.loads(payload)

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        self.request(browser, "/api/v1/identity/session",
                     body={"username": f"trader-{trader}", "password": f"pet-{trader}"})
        return browser

    def add_pets(self, pets):
        with closing(sqlite3.connect(self.database)) as database, database:
            database.executemany(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, 'poodle', ?, ?, '100', '8')", pets)

    def list_pet(self, trader, pet, asking_price):
        return self.request(self.traders[trader], LISTINGS, 201,
                            {"petId": pet, "askingPrice": asking_price})["listingId"]

    def bid(self, trader, listing, amount):
        return self.request(self.traders[trader], f"{LISTINGS}/{listing}/bids", 201, {"amount": amount})["bidId"]

    def accept(self, trader, bid):
        return self.request(self.traders[trader], f"/api/v1/bids/{bid}/accept", method="POST")

    def panel(self, trader, query=""):
        result = self.request(self.traders[trader], PANEL + query)
        self.assertEqual(set(result), {"inventory", "availableCash", "lockedCash", "totalPortfolioValue"})
        return result

    def assert_panel(self, panel, balances, values):
        rows = {row["lifecycle"]["petId"]: row for row in panel["inventory"]}
        self.assertEqual(len(panel["inventory"]), len(values))
        self.assertEqual({pet: row["marketValue"] for pet, row in rows.items()}, values)
        self.assertEqual((panel["availableCash"], panel["lockedCash"]), balances)
        self.assertEqual(panel["totalPortfolioValue"], sum(balances) + sum(values.values()))
        return rows

    def test_scoped_panel_and_market_value_precedence(self):
        live = datetime.now(timezone.utc).isoformat(sep=" ")
        self.add_pets([("retail", "trader-a", EXPIRED), ("live", "trader-a", live),
                       ("traded", "trader-b", EXPIRED), ("private-b", "trader-b", EXPIRED)])
        self.assertEqual(self.request(build_opener(), PANEL, 401), {"code": "authenticationRequired"})

        # A completed sale transfers the pet and establishes its secondary-market price.
        original_listing = self.list_pet("b", "traded", 30)
        self.accept("b", self.bid("a", original_listing, 25))
        retail_listing = self.list_pet("a", "retail", 60)
        retail_bid = self.bid("b", retail_listing, 12)

        a = self.panel("a", "?traderId=trader-b")
        live_row = next(row for row in a["inventory"] if row["lifecycle"]["petId"] == "live")
        intrinsic = live_row["lifecycle"]["intrinsicValue"]
        self.assertGreater(intrinsic, 0)
        rows = self.assert_panel(a, (75, 0), {"retail": 12, "live": intrinsic, "traded": 25})
        self.assertEqual(rows["retail"]["activeListing"], {"listingId": retail_listing, "askingPrice": 60})
        self.assertTrue(rows["retail"]["lifecycle"]["expired"])
        self.assertFalse(rows["live"]["lifecycle"]["expired"])
        self.assertEqual(set(rows["live"]["lifecycle"]),
                         {"petId", "breedId", "ageYears", "lifespanYears", "health", "desirability",
                          "intrinsicValue", "expired"})
        self.assertNotIn("activeListing", rows["live"])
        self.assertNotIn("activeListing", rows["traded"])
        self.assert_panel(self.panel("b"), (113, 12), {"private-b": 0})

        # Apply the persisted bid-withdrawal transition atomically in the scenario.
        with closing(sqlite3.connect(self.database)) as database, database:
            database.execute("UPDATE Bids SET Status='Withdrawn' WHERE BidId=?", (retail_bid,))
            database.execute(
                "UPDATE TraderCashPositions SET AvailableCash='125.0', LockedCash='0.0' WHERE TraderId='trader-b'")
        self.assert_panel(self.panel("a"), (75, 0), {"retail": 0, "live": intrinsic, "traded": 25})
        self.assert_panel(self.panel("b"), (125, 0), {"private-b": 0})

        # A zero active bid still takes precedence over a previously completed trade.
        relisted = self.list_pet("a", "traded", 40)
        free_bid = self.bid("b", relisted, 0)
        self.assert_panel(self.panel("a"), (75, 0), {"retail": 0, "live": intrinsic, "traded": 0})
        self.accept("a", free_bid)
        self.assert_panel(self.panel("b"), (125, 0), {"private-b": 0, "traded": 0})

    def test_no_inventory_cap_and_empty_panel(self):
        values = {f"pet-{number}": 0 for number in range(1025)}
        self.add_pets([(pet, "trader-a", EXPIRED) for pet in values])
        self.assert_panel(self.panel("a"), (100, 0), values)
        self.assert_panel(self.panel("b"), (100, 0), {})

    def test_reads_during_sale_match_a_complete_snapshot(self):
        self.add_pets([("sale", "trader-a", EXPIRED)])
        listing = self.list_pet("a", "sale", 75)
        bid = self.bid("b", listing, 12)
        before = self.panel("a")
        with ThreadPoolExecutor(max_workers=2) as pool:
            sale = pool.submit(self.accept, "a", bid)
            during = [self.panel("a") for _ in range(12)]
            sale.result()
        after = self.panel("a")
        def assert_before(panel):
            rows = self.assert_panel(panel, (100, 0), {"sale": 12})
            self.assertEqual(rows["sale"]["activeListing"], {"listingId": listing, "askingPrice": 75})

        assert_before(before)
        self.assert_panel(after, (112, 0), {})
        for panel in during:
            if panel["inventory"]:
                assert_before(panel)
            else:
                self.assert_panel(panel, (112, 0), {})


if __name__ == "__main__":
    unittest.main()

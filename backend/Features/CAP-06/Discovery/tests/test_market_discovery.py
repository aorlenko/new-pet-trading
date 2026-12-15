"""Verify the trader-facing discovery routes against disposable SQLite."""

import json
import re
import sqlite3
import subprocess
import tempfile
import time
import unittest
from contextlib import closing
from datetime import datetime, timedelta, timezone
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


BACKEND = Path(__file__).resolve().parents[4]
MARKET = "/api/v1/market/listings"
LISTINGS = "/api/v1/listings"
YEAR = timedelta(days=365.25)
NOT_FOUND = (404, {"code": "listingNotFound"})


class MarketDiscoveryTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", "--nologo"], cwd=BACKEND, check=True, timeout=120)
        directory = Path(cls.enterClassContext(tempfile.TemporaryDirectory()))
        cls.database = directory / "discovery.db"
        log_path = directory / "api.log"
        with log_path.open("wb") as log:
            process = subprocess.Popen([
                "dotnet", str(BACKEND / "bin/Debug/net10.0/TradingPets.Api.dll"),
                "--urls", "http://127.0.0.1:0",
                "--ConnectionStrings:TradingPets", f"Data Source={cls.database}",
                "--ValuationScheduler:IntervalSeconds", "3600",
                "--Accounts:StartingCash:trader-a", "300",
                "--Accounts:StartingCash:trader-b", "300",
            ], cwd=directory, stdout=log, stderr=subprocess.STDOUT)
        cls.addClassCleanup(process.wait, 15)
        cls.addClassCleanup(process.terminate)
        deadline = time.monotonic() + 30
        while process.poll() is None and time.monotonic() < deadline:
            match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)",
                              log_path.read_text(encoding="utf-8", errors="replace"))
            if match:
                cls.base_url = match[1]
                return
            time.sleep(0.1)
        raise RuntimeError(log_path.read_text(encoding="utf-8", errors="replace"))

    def send(self, browser, path, *, body=None, method=None):
        headers = {"Content-Type": "application/json"} if body is not None else {}
        data = json.dumps(body).encode() if body is not None else None
        request = Request(self.base_url + path, data=data, headers=headers, method=method)
        try:
            response = browser.open(request, timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            return response.status, json.loads(payload) if payload else None

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        status, _ = self.send(browser, "/api/v1/identity/session",
                              body={"username": f"trader-{trader}", "password": f"pet-{trader}"})
        self.assertEqual(status, 200)
        return browser

    def list_pet(self, seller, pet_id, asking_price):
        status, listing = self.send(seller, LISTINGS, body={"petId": pet_id, "askingPrice": asking_price})
        self.assertEqual(status, 201, listing)
        return listing

    def sell(self, seller, buyer, listing, price):
        status, bid = self.send(buyer, f"{LISTINGS}/{listing['listingId']}/bids", body={"amount": price})
        self.assertEqual(status, 201, bid)
        status, result = self.send(seller, f"/api/v1/bids/{bid['bidId']}/accept", method="POST")
        self.assertEqual(status, 200, result)

    def analyze(self, browser, listing_id):
        return self.send(browser, f"{LISTINGS}/{listing_id}/analysis")

    def test_authentication(self):
        anonymous = build_opener()
        self.assertEqual(self.send(anonymous, MARKET), (401, None))
        self.assertEqual(self.analyze(anonymous, "unknown"), (401, None))

    def test_market_order_trade_history_analysis_and_closure(self):
        seller, buyer, viewer = (self.sign_in(trader) for trader in "abc")
        self.assertEqual(self.send(viewer, MARKET), (200, {"listings": []}))

        status, purchase = self.send(seller, "/api/v1/new-pet-purchases",
                                     body={"lines": [{"breed": "Poodle", "quantity": 1}]})
        self.assertEqual(status, 200, purchase)
        poodle_id = purchase["pets"][0]["petId"]
        now = datetime.now(timezone.utc)
        with closing(sqlite3.connect(self.database)) as database, database:
            database.execute("UPDATE Pets SET CreatedAt = ? WHERE Id = ?",
                             ((now - 2 * YEAR).isoformat(sep=" "), poodle_id))
            database.executemany(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, ?, 'trader-a', ?, ?, ?)",
                [("other-poodle", "poodle", now.isoformat(sep=" "), "100", "9"),
                 ("expired-bulldog", "bulldog", (now - 11 * YEAR).isoformat(sep=" "), "70", "6")],
            )
            database.execute("UPDATE BreedSupply SET Remaining = 0 WHERE BreedId = 'bulldog'")
            database.execute("INSERT INTO PetTradePrices (PetId, Price) VALUES ('other-poodle', '60')")

        first = self.list_pet(seller, "expired-bulldog", 50)
        self.sell(seller, buyer, first, 40)
        self.assertEqual(self.analyze(viewer, first["listingId"]), NOT_FOUND)
        second = self.list_pet(buyer, "expired-bulldog", 55)
        self.sell(buyer, seller, second, 45.25)
        self.assertEqual(self.analyze(viewer, second["listingId"]), NOT_FOUND)

        bulldog = self.list_pet(seller, "expired-bulldog", 50)
        poodle = self.list_pet(seller, poodle_id, 75.5)
        status, bid = self.send(buyer, f"{LISTINGS}/{poodle['listingId']}/bids", body={"amount": 70})
        self.assertEqual(status, 201, bid)
        self.assertEqual(self.send(viewer, MARKET), (200, {"listings": [
            {"listing": poodle, "breedId": "poodle", "breedName": "Poodle",
             "mostRecentTradePrice": None, "newSupplyCount": 2},
            {"listing": bulldog, "breedId": "bulldog", "breedName": "Bulldog",
             "mostRecentTradePrice": 45.25, "newSupplyCount": 0},
        ]}))

        status, analysis = self.analyze(viewer, poodle["listingId"])
        self.assertEqual(status, 200, analysis)
        self.assertAlmostEqual(analysis["pet"].pop("ageYears"), 2, delta=0.0001)
        self.assertEqual(analysis, {"breedName": "Poodle", "maintenanceCost": 6, "pet": {
            "petId": poodle_id, "breedId": "poodle", "lifespanYears": 14,
            "health": 100, "desirability": 9, "intrinsicValue": 84.86, "expired": False,
        }})
        status, analysis = self.analyze(viewer, bulldog["listingId"])
        self.assertEqual(status, 200, analysis)
        self.assertAlmostEqual(analysis["pet"].pop("ageYears"), 11, delta=0.0001)
        self.assertEqual(analysis, {"breedName": "Bulldog", "maintenanceCost": 7, "pet": {
            "petId": "expired-bulldog", "breedId": "bulldog", "lifespanYears": 10,
            "health": 70, "desirability": 6, "intrinsicValue": 0, "expired": True,
        }})

        self.assertEqual(self.analyze(viewer, "%20"), (400, {"code": "invalidListingId"}))
        self.assertEqual(self.analyze(viewer, "unknown"), NOT_FOUND)
        self.assertEqual(self.analyze(viewer, poodle["listingId"].upper()), NOT_FOUND)
        status, result = self.send(seller, f"{LISTINGS}/{poodle['listingId']}/withdraw", method="POST")
        self.assertEqual(status, 200, result)
        self.assertEqual(self.analyze(viewer, poodle["listingId"]), NOT_FOUND)
        status, market = self.send(viewer, MARKET)
        self.assertEqual(status, 200, market)
        self.assertEqual([row["listing"] for row in market["listings"]], [bulldog])
        relisted = self.list_pet(seller, poodle_id, 80)
        self.assertNotEqual(relisted["listingId"], poodle["listingId"])
        self.assertEqual(self.analyze(viewer, poodle["listingId"]), NOT_FOUND)
        self.assertEqual(self.analyze(viewer, relisted["listingId"])[0], 200)


if __name__ == "__main__":
    unittest.main()

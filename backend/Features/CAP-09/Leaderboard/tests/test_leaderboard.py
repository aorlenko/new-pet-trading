"""Verify the leaderboard contract against the real API and a disposable SQLite market."""

import json
import re
import sqlite3
import subprocess
import tempfile
import time
import unittest
from contextlib import closing
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


BACKEND = Path(__file__).resolve().parents[4]
LEADERBOARD = "/api/v1/leaderboard"
PANEL = "/api/v1/me/trader-panel"
LISTINGS = "/api/v1/listings"


class LeaderboardTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", "--nologo"], cwd=BACKEND, check=True, timeout=120)
        directory = Path(cls.enterClassContext(tempfile.TemporaryDirectory()))
        cls.database = directory / "leaderboard.db"
        cls.log = directory / "api.log"
        with cls.log.open("wb") as output:
            process = subprocess.Popen([
                "dotnet", str(BACKEND / "bin/Debug/net10.0/TradingPets.Api.dll"),
                "--urls", "http://127.0.0.1:0",
                "--ConnectionStrings:TradingPets", f"Data Source={cls.database}",
                "--Accounts:StartingCash:trader-a", "470",
                "--Accounts:StartingCash:trader-b", "500",
                "--Accounts:StartingCash:trader-c", "450",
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

    def request(self, browser, path, status=200, *, body=None, method=None, cookie=None):
        headers = {"Content-Type": "application/json"} if body is not None else {}
        if cookie is not None:
            headers["Cookie"] = cookie
        data = json.dumps(body).encode() if body is not None else None
        request = Request(self.base_url + path, data=data, headers=headers, method=method)
        try:
            response = browser.open(request, timeout=10)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            self.assertEqual(response.status, status, f"{method or request.get_method()} {path}: {payload!r}")
            if status == 401:
                self.assertEqual(payload, b"")
                return
            if path == LEADERBOARD:
                self.assertEqual(response.headers["Cache-Control"], "no-store")
            return json.loads(payload)

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        identity = self.request(browser, "/api/v1/identity/session",
                                body={"username": f"trader-{trader}", "password": f"pet-{trader}"})
        return identity["displayName"], browser

    def assert_shared_totals(self, traders, expected):
        owner_totals = {
            name: self.request(browser, PANEL)["totalPortfolioValue"] for name, browser in traders
        }
        self.assertEqual(owner_totals, expected)
        entries = [{"traderName": name, "totalPortfolioValue": total} for name, total in expected.items()]
        for name, browser in traders:
            with self.subTest(viewer=name):
                result = self.request(browser, LEADERBOARD)
                self.assertEqual(set(result), {"entries"})
                self.assertCountEqual(result["entries"], entries)

    def test_requires_a_valid_trader_session(self):
        self.request(build_opener(), LEADERBOARD, 401)
        self.request(build_opener(), LEADERBOARD, 401, cookie="trading-pets-session=invalid")

    def test_all_traders_see_only_names_and_totals_before_and_after_a_trade(self):
        with closing(sqlite3.connect(self.database)) as database, database:
            database.execute(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES ('sale', 'poodle', 'trader-a', '2000-01-01 00:00:00+00:00', '100', '8')")

        traders = [self.sign_in(letter) for letter in "abc"]
        seller, buyer, _ = [browser for _, browser in traders]
        self.assert_shared_totals(traders, {"Trader A": 470, "Trader B": 500, "Trader C": 450})

        listing = self.request(seller, LISTINGS, 201, body={"petId": "sale", "askingPrice": 25})
        bid = self.request(buyer, f"{LISTINGS}/{listing['listingId']}/bids", 201, body={"amount": 12.5})
        self.assert_shared_totals(traders, {"Trader A": 482.5, "Trader B": 500, "Trader C": 450})

        self.request(seller, f"/api/v1/bids/{bid['bidId']}/accept", method="POST")
        # Settlement converts the buyer's locked cash into a holding of equal value.
        self.assert_shared_totals(traders, {"Trader A": 482.5, "Trader B": 500, "Trader C": 450})


if __name__ == "__main__":
    unittest.main()

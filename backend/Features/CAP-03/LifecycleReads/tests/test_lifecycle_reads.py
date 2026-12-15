"""Exercise the normal lifecycle route with authenticated sessions and disposable SQLite data."""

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
YEAR = timedelta(days=365.25)


class LifecycleReadsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", "--nologo"], cwd=BACKEND, check=True, timeout=120)
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        directory = Path(temp.name)
        cls.database = directory / "pets.db"
        log_path = directory / "api.log"
        with log_path.open("wb") as log:
            process = subprocess.Popen([
                "dotnet", str(BACKEND / "bin/Debug/net10.0/TradingPets.Api.dll"),
                "--urls", "http://127.0.0.1:0",
                "--ConnectionStrings:TradingPets", f"Data Source={cls.database}",
                "--ValuationScheduler:IntervalSeconds", "3600",
            ], cwd=directory, stdout=log, stderr=subprocess.STDOUT)
        cls.addClassCleanup(cls.stop_app, process)
        deadline = time.monotonic() + 30
        while process.poll() is None and time.monotonic() < deadline:
            log = log_path.read_text(encoding="utf-8", errors="replace")
            match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", log)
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

    def send(self, browser, path, *, body=None, headers=None):
        request = Request(self.base_url + path, headers=headers or {})
        if body is not None:
            request.data = json.dumps(body).encode()
            request.add_header("Content-Type", "application/json")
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

    def read(self, browser, pet_id, **kwargs):
        return self.send(browser, f"/api/v1/pets/{pet_id}/lifecycle", **kwargs)

    def add_pet(self, pet_id, created_at):
        with closing(sqlite3.connect(self.database)) as connection, connection:
            connection.execute(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, 'poodle', 'trader-a', ?, '80', '5')",
                (pet_id, created_at.isoformat(sep=" ")),
            )

    def test_owner_market_visibility_and_canonical_snapshot(self):
        owner, viewer, anonymous = self.sign_in("a"), self.sign_in("b"), build_opener()
        self.add_pet("lifecycle-pet", datetime.now(timezone.utc) - 3 * YEAR)

        status, snapshot = self.read(owner, "lifecycle-pet")
        self.assertEqual(status, 200)
        self.assertAlmostEqual(snapshot.pop("ageYears"), 3, places=6)
        self.assertEqual(snapshot, {"petId": "lifecycle-pet", "breedId": "poodle",
                                    "lifespanYears": 14, "health": 80, "desirability": 5,
                                    "intrinsicValue": 34.57, "expired": False})
        hidden = (404, {"code": "petNotFound"})
        self.assertEqual(self.read(viewer, "lifecycle-pet"), self.read(viewer, "unknown"))
        self.assertEqual(self.read(viewer, "lifecycle-pet"), hidden)
        self.assertEqual(self.read(owner, "Lifecycle-pet"), hidden)

        status, listing = self.send(owner, "/api/v1/listings",
                                    body={"petId": "lifecycle-pet", "askingPrice": 20})
        self.assertEqual(status, 201)
        self.assertEqual(self.read(viewer, "lifecycle-pet")[0], 200)
        self.assertEqual(self.read(anonymous, "lifecycle-pet"), (401, None))
        self.assertEqual(self.read(anonymous, "lifecycle-pet", headers={
            "Cookie": "trading-pets-session=invalid"}), (401, None))

        with closing(sqlite3.connect(self.database)) as connection, connection:
            connection.execute("UPDATE Listings SET IsActive = 0 WHERE ListingId = ?", (listing["listingId"],))
        self.assertEqual(self.read(viewer, "lifecycle-pet"), hidden)
        self.assertEqual(self.read(owner, "lifecycle-pet")[0], 200)

    def test_expiry_between_valuation_ticks(self):
        owner = self.sign_in("a")
        expires_at = datetime.now(timezone.utc) + timedelta(seconds=4)
        self.add_pet("lifecycle-boundary", expires_at - 14 * YEAR)
        status, before = self.read(owner, "lifecycle-boundary")
        self.assertEqual(status, 200)
        self.assertLess(before["ageYears"], 14)
        self.assertIs(before["expired"], False)

        time.sleep(max(0, (expires_at - datetime.now(timezone.utc)).total_seconds()) + 0.05)
        status, after = self.read(owner, "lifecycle-boundary")
        self.assertEqual(status, 200)
        self.assertGreaterEqual(after["ageYears"], 14)
        self.assertIs(after["expired"], True)
        self.assertEqual(after["intrinsicValue"], 0)
        self.assertEqual((after["health"], after["desirability"]), (80, 5))


if __name__ == "__main__":
    unittest.main()

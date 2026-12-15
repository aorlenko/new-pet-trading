"""Build a disposable API and verify valuation commits, expiry and authenticated SSE."""

import json
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import time
import unittest
from contextlib import closing, contextmanager
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from http.cookiejar import CookieJar
from pathlib import Path
from unittest.mock import patch
from urllib.request import HTTPCookieProcessor, Request, build_opener

FIXTURE = Path(__file__).with_name("ValuationScenario.cs.txt")
BACKEND = FIXTURE.resolve().parents[4]
sys.path.insert(0, str(BACKEND / "ReferenceData" / "tests"))
from test_bootstrap import running_backend


class ValuationTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        source = Path(temp.name) / "backend"
        shutil.copytree(BACKEND, source, ignore=shutil.ignore_patterns(
            "bin", "obj", "*.db*", "*.sqlite*", "__pycache__"))
        shutil.copyfile(FIXTURE, source / "ValuationScenario.cs")
        subprocess.run(["dotnet", "build", "--nologo"], cwd=source, check=True, timeout=120)
        cls.api = source / "bin/Debug/net10.0/TradingPets.Api.dll"

    @contextmanager
    def scenario(self):
        with tempfile.TemporaryDirectory() as directory:
            database = Path(directory) / "valuation.db"
            with running_backend(self.api, database):
                pass
            yield database

    def open(self, browser, url, path, body=None, timeout=10):
        data = json.dumps(body).encode() if body is not None else None
        headers = {"Content-Type": "application/json"} if data is not None else {}
        return browser.open(Request(url + path, data=data, headers=headers), timeout=timeout)

    def sign_in(self, url, letter):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        with self.open(browser, url, "/api/v1/identity/session", {
            "username": f"trader-{letter}", "password": f"pet-{letter}",
        }) as response:
            self.assertEqual(json.load(response)["traderId"], f"trader-{letter}")
        return browser

    def stream(self, browser, url, timeout):
        response = self.open(browser, url, "/api/v1/refresh", timeout=timeout)
        self.addCleanup(response.close)
        self.assertEqual(response.readline().rstrip(), b": connected")
        self.assertEqual(response.readline().strip(), b"")
        return response

    def frame(self, stream, *required, optional=()):
        self.assertEqual(stream.readline().rstrip(), b"event: refresh")
        payload = json.loads(stream.readline().removeprefix(b"data: "))
        self.assertEqual(set(payload), {"resources"})
        self.assertEqual(len(payload["resources"]), len(set(payload["resources"])))
        self.assertLessEqual(set(required), set(payload["resources"]))
        self.assertLessEqual(set(payload["resources"]), set(required) | set(optional))
        self.assertEqual(stream.readline().strip(), b"")

    def seed(self, database, pet_id, created, health=80, desirability=5, listed=None):
        with closing(sqlite3.connect(database)) as connection, connection:
            connection.execute(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, 'labrador', 'trader-a', ?, ?, ?)",
                (pet_id, created.isoformat(sep=" "), str(health), str(desirability)),
            )
            if listed is not None:
                connection.execute(
                    "INSERT INTO Listings (ListingId, PetId, SellerId, AskingPrice, ListedAt, IsActive)"
                    " VALUES (?, ?, 'trader-a', '20', 0, ?)",
                    (pet_id + "-listing", pet_id, listed),
                )

    def snapshot(self, browser, url, pet_id):
        with self.open(browser, url, "/api/test/valuation/" + pet_id) as response:
            return json.load(response, parse_float=Decimal)

    def metrics(self, database, pet_id):
        with closing(sqlite3.connect(database)) as connection:
            return tuple(map(Decimal, connection.execute(
                "SELECT Health, Desirability FROM Pets WHERE Id = ?", (pet_id,),
            ).fetchone()))

    def assert_committed_update(self, database, browser, url, retail_price=100):
        health, desirability = self.metrics(database, "fresh")
        self.assertNotEqual((health, desirability), (80, 5))
        self.assertLessEqual(76, health)
        self.assertLessEqual(health, 84)
        self.assertLessEqual(Decimal("4.75"), desirability)
        self.assertLessEqual(desirability, Decimal("5.25"))
        snapshot = self.snapshot(browser, url, "fresh")
        self.assertEqual((snapshot["health"], snapshot["desirability"]), (health, desirability))
        self.assertFalse(snapshot["expired"])
        value = retail_price * (health / 100) * (desirability / 10) * (1 - snapshot["ageYears"] / 12)
        self.assertAlmostEqual(snapshot["intrinsicValue"], value, delta=Decimal("0.005"))

    def test_expiry_between_ticks_and_default_tick(self):
        with self.scenario() as database:
            now = datetime.now(timezone.utc)
            private_expiry = now + timedelta(seconds=8)
            public_expiry = now + timedelta(seconds=13)
            lifespan = timedelta(days=12 * 365.25)
            self.seed(database, "private-expiry", private_expiry - lifespan, listed=False)
            self.seed(database, "public-expiry", public_expiry - lifespan, listed=True)
            self.seed(database, "fresh", now)
            with patch.dict("os.environ") as environment:
                environment.pop("ValuationScheduler__IntervalSeconds", None)
                started = time.monotonic()
                with running_backend(self.api, database) as url:
                    owner, viewer = (self.sign_in(url, letter) for letter in "ab")
                    with self.stream(owner, url, 65) as own, self.stream(viewer, url, 65) as other:
                        self.assertFalse(self.snapshot(owner, url, "private-expiry")["expired"])
                        self.frame(own, "traderPanel", "petLifecycle", "petAnalysis")
                        expired = self.snapshot(owner, url, "private-expiry")
                        self.assertTrue(expired["expired"])
                        self.assertEqual(expired["intrinsicValue"], 0)
                        self.assertLess(datetime.now(timezone.utc), public_expiry)
                        self.frame(own, "traderPanel", "petLifecycle", "petAnalysis", "marketView")
                        self.frame(other, "petLifecycle", "petAnalysis", "marketView")
                        self.assertTrue(self.snapshot(viewer, url, "public-expiry")["expired"])
                        self.assertEqual(self.snapshot(viewer, url, "public-expiry")["intrinsicValue"], 0)
                        self.assertLess(datetime.now(timezone.utc), public_expiry + timedelta(seconds=3))
                        with closing(sqlite3.connect(database)) as connection:
                            self.assertEqual(connection.execute(
                                "SELECT IsActive FROM Listings WHERE PetId = 'public-expiry'",
                            ).fetchone(), (1,))
                        self.assertEqual(self.metrics(database, "fresh"), (80, 5))
                        self.frame(own, "traderPanel", "petLifecycle", "petAnalysis", "marketView",
                                   optional=("leaderboard",))
                        self.assertGreaterEqual(time.monotonic() - started, 59)
                        self.assertLess(time.monotonic() - started, 67)
                        self.assert_committed_update(database, owner, url)

    def test_configured_tick_routes_unlisted_metrics_only_to_owner(self):
        with self.scenario() as database:
            now = datetime.now(timezone.utc)
            self.seed(database, "fresh", now, listed=False)
            self.seed(database, "upper", now, health=100, desirability=10)
            self.seed(database, "lower", now, health=0, desirability=1)
            # Make the public total change observable even after cent rounding.
            with closing(sqlite3.connect(database)) as connection, connection:
                connection.execute("UPDATE Breeds SET RetailPrice = '1000000' WHERE Id = 'labrador'")
            with patch.dict("os.environ", {"ValuationScheduler__IntervalSeconds": "3"}):
                with running_backend(self.api, database) as url:
                    owner, viewer = (self.sign_in(url, letter) for letter in "ab")
                    with self.stream(owner, url, 5) as own, self.stream(viewer, url, 5) as other:
                        self.frame(own, "traderPanel", "petLifecycle", "petAnalysis", "leaderboard")
                        self.frame(other, "leaderboard")
                        self.assert_committed_update(database, owner, url, retail_price=1000000)
                        for pet_id in ("upper", "lower"):
                            health, desirability = self.metrics(database, pet_id)
                            self.assertTrue(0 <= health <= 100)
                            self.assertTrue(1 <= desirability <= 10)


if __name__ == "__main__":
    unittest.main()

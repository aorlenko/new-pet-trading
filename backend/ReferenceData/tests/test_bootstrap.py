"""Run with python backend/ReferenceData/tests/test_bootstrap.py <published API DLL>."""

import os
from pathlib import Path
import re
import sqlite3
import subprocess
import sys
import tempfile
import time
import unittest
from contextlib import closing, contextmanager
from decimal import Decimal
from urllib.request import urlopen


EXPECTED_BREEDS = {
    "labrador": ("Dog", "Labrador", 12, 8, 5, 100),
    "beagle": ("Dog", "Beagle", 13, 7, 4, 90),
    "poodle": ("Dog", "Poodle", 14, 9, 6, 110),
    "bulldog": ("Dog", "Bulldog", 10, 6, 7, 80),
    "pit-bull": ("Dog", "Pit Bull", 11, 5, 5, 70),
    "siamese": ("Cat", "Siamese", 15, 9, 4, 90),
    "persian": ("Cat", "Persian", 14, 8, 6, 85),
    "maine-coon": ("Cat", "Maine Coon", 16, 7, 5, 80),
    "bengal": ("Cat", "Bengal", 12, 6, 5, 75),
    "sphynx": ("Cat", "Sphynx", 13, 5, 7, 70),
    "parakeet": ("Bird", "Parakeet", 8, 7, 3, 25),
    "canary": ("Bird", "Canary", 10, 6, 2, 20),
    "cockatiel": ("Bird", "Cockatiel", 12, 8, 3, 30),
    "macaw": ("Bird", "Macaw", 50, 9, 8, 120),
    "lovebird": ("Bird", "Lovebird", 15, 5, 3, 15),
    "goldfish": ("Fish", "Goldfish", 10, 5, 2, 5),
    "betta": ("Fish", "Betta", 5, 6, 1, 6),
    "guppy": ("Fish", "Guppy", 3, 4, 1, 4),
    "angelfish": ("Fish", "Angelfish", 8, 7, 2, 8),
    "clownfish": ("Fish", "Clownfish", 6, 8, 3, 10),
}


@contextmanager
def running_backend(api_dll, database):
    log_path = database.with_suffix(".log")
    environment = {
        **os.environ,
        "ConnectionStrings__TradingPets": f"Data Source={database}",
        "Logging__LogLevel__Default": "Warning",
        "Logging__LogLevel__Microsoft.Hosting.Lifetime": "Information",
    }
    with log_path.open("wb") as log, subprocess.Popen(
        ["dotnet", str(api_dll), "--urls", "http://127.0.0.1:0"],
        cwd=database.parent,
        env=environment,
        stdout=log,
        stderr=subprocess.STDOUT,
    ) as process:
        try:
            deadline = time.monotonic() + 30
            while process.poll() is None and time.monotonic() < deadline:
                output = log_path.read_text(encoding="utf-8", errors="replace")
                listener = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", output)
                if listener:
                    yield listener.group(1)
                    return
                time.sleep(0.1)
            raise RuntimeError(log_path.read_text(encoding="utf-8", errors="replace"))
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()


class BreedBootstrapTest(unittest.TestCase):
    def assert_breeds(self, connection):
        rows = connection.execute(
            """SELECT Id, Type, Name, LifespanYears, InitialDesirability,
                      MaintenanceCost, RetailPrice, InitialHealth, InitialAgeYears
               FROM Breeds"""
        ).fetchall()
        self.assertEqual(len(rows), len(EXPECTED_BREEDS))
        breeds = {
            breed_id: (kind, name, lifespan, desirability, Decimal(cost), Decimal(price), health, age)
            for breed_id, kind, name, lifespan, desirability, cost, price, health, age in rows
        }
        self.assertEqual(breeds, {breed_id: (*values, 100, 0) for breed_id, values in EXPECTED_BREEDS.items()})

    def assert_supply(self, connection, expected):
        rows = connection.execute("SELECT BreedId, Remaining FROM BreedSupply").fetchall()
        self.assertEqual(len(rows), len(expected))
        self.assertEqual(dict(rows), expected)

    def test_seed_all_breeds_and_preserve_depleted_stock_after_restart(self):
        with tempfile.TemporaryDirectory() as directory:
            database = Path(directory) / "trading-pets.db"
            expected_stock = dict.fromkeys(EXPECTED_BREEDS, 3)

            with running_backend(API_DLL, database) as url:
                with urlopen(f"{url}/health/ready", timeout=5) as response:
                    self.assertEqual(response.status, 200)
                with closing(sqlite3.connect(database)) as connection, connection:
                    self.assert_breeds(connection)
                    self.assert_supply(connection, expected_stock)
                    connection.execute("UPDATE BreedSupply SET Remaining = 0 WHERE BreedId = 'labrador'")

            expected_stock["labrador"] = 0
            with running_backend(API_DLL, database) as url:
                with urlopen(f"{url}/health/ready", timeout=5) as response:
                    self.assertEqual(response.status, 200)
                with closing(sqlite3.connect(database)) as connection:
                    self.assert_breeds(connection)
                    self.assert_supply(connection, expected_stock)


if __name__ == "__main__":
    API_DLL = Path(sys.argv.pop(1)).resolve(strict=True)
    unittest.main()

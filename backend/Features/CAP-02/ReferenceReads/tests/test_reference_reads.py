"""Run with python backend/Features/CAP-02/ReferenceReads/tests/test_reference_reads.py <API DLL>."""

import json
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "ReferenceData" / "tests"))
from test_bootstrap import EXPECTED_BREEDS, running_backend


DICTIONARY = "/api/v1/pet-dictionary"
SUPPLY = "/api/v1/new-supply"


class ReferenceReadsTest(unittest.TestCase):
    def request(self, browser, url, path, method="GET", body=None):
        data = json.dumps(body).encode() if body is not None else None
        headers = {"Content-Type": "application/json"} if data is not None else {}
        try:
            response = browser.open(Request(url + path, data, headers, method=method), timeout=5)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            return response.status, json.loads(payload) if payload else None

    def sign_in(self, browser, url):
        status, _ = self.request(browser, url, "/api/v1/identity/session", "POST", {
            "username": "trader-a", "password": "pet-a",
        })
        self.assertEqual(status, 200)

    def assert_dictionary(self, browser, url):
        status, payload = self.request(browser, url, DICTIONARY)
        self.assertEqual(status, 200)
        breeds = payload["breeds"]
        self.assertEqual(len(breeds), 20)
        expected = {
            breed_id: {
                "breedId": breed_id, "type": kind, "breed": name, "lifespanYears": lifespan,
                "startingDesirability": desirability, "maintenanceCost": maintenance,
                "startingHealthPercent": 100, "startingAgeYears": 0, "fixedRetailPrice": price,
            }
            for breed_id, (kind, name, lifespan, desirability, maintenance, price) in EXPECTED_BREEDS.items()
        }
        self.assertEqual({row["breedId"]: row for row in breeds}, expected)

    def assert_supply(self, browser, url, labrador_stock):
        status, payload = self.request(browser, url, SUPPLY)
        self.assertEqual(status, 200)
        supplies = payload["supplies"]
        self.assertEqual(len(supplies), 20)
        expected = {
            breed_id: {
                "breedId": breed_id, "breed": values[1],
                "newSupplyCount": labrador_stock if breed_id == "labrador" else 3,
            }
            for breed_id, values in EXPECTED_BREEDS.items()
        }
        self.assertEqual({row["breedId"]: row for row in supplies}, expected)

    def test_dictionary_and_supply_require_a_trader_and_are_read_only(self):
        with tempfile.TemporaryDirectory() as directory:
            database = Path(directory) / "trading-pets.db"
            browser = build_opener(HTTPCookieProcessor(CookieJar()))
            with running_backend(API_DLL, database) as url:
                for path in (DICTIONARY, SUPPLY):
                    self.assertEqual(self.request(browser, url, path), (401, None))
                self.sign_in(browser, url)
                for path in (DICTIONARY, SUPPLY):
                    self.assertEqual(self.request(browser, url, path, "PUT", {})[0], 405)
                self.assert_dictionary(browser, url)
                self.assert_supply(browser, url, labrador_stock=3)

    def test_supply_reads_committed_stock_including_zero_and_preserves_it_after_restart(self):
        with tempfile.TemporaryDirectory() as directory:
            database = Path(directory) / "trading-pets.db"
            browser = build_opener(HTTPCookieProcessor(CookieJar()))
            with running_backend(API_DLL, database) as url:
                self.sign_in(browser, url)
                self.assert_supply(browser, url, labrador_stock=3)
                # Simulate the committed stock change without depending on the purchase feature.
                with closing(sqlite3.connect(database)) as connection, connection:
                    changed = connection.execute(
                        "UPDATE BreedSupply SET Remaining = 0 WHERE BreedId = ?", ("labrador",)
                    )
                    self.assertEqual(changed.rowcount, 1)
                self.assert_supply(browser, url, labrador_stock=0)

            with running_backend(API_DLL, database) as url:
                self.sign_in(browser, url)
                self.assert_dictionary(browser, url)
                self.assert_supply(browser, url, labrador_stock=0)


if __name__ == "__main__":
    API_DLL = Path(sys.argv.pop(1)).resolve(strict=True)
    unittest.main()

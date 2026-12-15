"""Build a disposable API with listing-operation probes and test the CAP-05 write path."""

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
from datetime import datetime
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


FIXTURE = Path(__file__).with_name("ListingScenario.cs.txt")
BACKEND = FIXTURE.resolve().parents[4]
LISTINGS = "/api/v1/listings"


class ListingTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        directory = Path(temp.name)
        source = directory / "backend"
        shutil.copytree(BACKEND, source, ignore=shutil.ignore_patterns(
            "bin", "obj", "*.db*", "*.sqlite*", "__pycache__"))
        shutil.copyfile(FIXTURE, source / "ListingScenario.cs")
        subprocess.run(["dotnet", "build", "--nologo"], cwd=source, check=True, timeout=120)
        cls.database = directory / "listings.db"
        log_path = directory / "api.log"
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
        with closing(sqlite3.connect(cls.database)) as connection, connection:
            connection.executemany(
                "INSERT INTO Pets (Id, BreedId, OwnerId, CreatedAt, Health, Desirability)"
                " VALUES (?, 'poodle', ?, ?, '100', '9')",
                [("expired", "trader-a", "2000-01-01 00:00:00+00:00"),
                 ("fresh", "trader-a", "2026-12-14 00:00:00+00:00"),
                 ("race", "trader-a", "2026-12-14 00:00:00+00:00"),
                 ("other", "trader-b", "2026-12-14 00:00:00+00:00")])

    @staticmethod
    def stop_app(process):
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=10)

    def send(self, browser, path, *, method="GET", body=None, raw=None):
        data = json.dumps(body).encode() if body is not None else raw
        headers = {"Content-Type": "application/json"} if data is not None else {}
        return browser.open(Request(self.base_url + path, data=data, method=method, headers=headers), timeout=10)

    def sign_in(self, trader):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        with self.send(browser, "/api/v1/identity/session", method="POST",
                       body={"username": f"trader-{trader}", "password": f"pet-{trader}"}) as response:
            self.assertEqual(json.load(response)["traderId"], f"trader-{trader}")
        return browser

    def listing(self, browser, body=None, raw=None):
        try:
            response = self.send(browser, LISTINGS, method="POST", body=body, raw=raw)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            return response.status, json.loads(payload) if payload else None

    def read(self, browser, path, method="GET"):
        with self.send(browser, path, method=method) as response:
            return json.load(response)

    def stream(self, browser):
        response = self.send(browser, "/api/v1/refresh")
        self.addCleanup(response.close)
        self.assertEqual(response.readline().rstrip(), b": connected")
        self.assertEqual(response.readline().strip(), b"")
        return response

    def expect_refresh(self, stream, *selectors):
        self.assertEqual(stream.readline().rstrip(), b"event: refresh")
        self.assertEqual(json.loads(stream.readline().removeprefix(b"data: ")), {"resources": list(selectors)})
        self.assertEqual(stream.readline().strip(), b"")

    def test_create_refresh_close_and_relist(self):
        seller, viewer = self.sign_in("a"), self.sign_in("b")
        seller_stream, viewer_stream = self.stream(seller), self.stream(viewer)
        expired_path = "/test/listing-state/expired"
        before = self.read(seller, expired_path)["pet"]
        self.assertTrue(before["expired"])
        self.assertEqual(before["intrinsicValue"], 0)
        self.assertEqual(self.listing(build_opener(), {"petId": "expired", "askingPrice": 55}), (401, None))
        invalid = [b"", b"{", b"null", b"[]", b"{}", b'{"petId":"expired","askingPrice":"55"}',
                   b'{"petId":"expired","askingPrice":1e999}', b'{"petId":"","askingPrice":55}',
                   b'{"petId":"expired","askingPrice":55,"sellerId":"trader-b"}']
        for raw in invalid:
            with self.subTest(raw=raw):
                status, error = self.listing(seller, raw=raw)
                self.assertEqual((status, error["code"]), (400, "invalid_listing_request"))
        for pet, price, expected in [
            ("expired", 0, (400, "invalid_listing_request")),
            ("expired", -1, (400, "invalid_listing_request")),
            ("other", 55, (403, "pet_not_owned")),
            ("unknown", 55, (404, "pet_not_found")),
        ]:
            status, error = self.listing(seller, {"petId": pet, "askingPrice": price})
            self.assertEqual((status, error["code"]), expected)

        status, first = self.listing(seller, {"petId": "expired", "askingPrice": 55.25})
        self.assertEqual(status, 201)
        self.assertEqual(set(first), {"listingId", "petId", "sellerId", "askingPrice", "listedAt"})
        self.assertEqual((first["petId"], first["sellerId"], first["askingPrice"]), ("expired", "trader-a", 55.25))
        self.assertIsNotNone(datetime.fromisoformat(first["listedAt"]).utcoffset())
        self.expect_refresh(seller_stream, "marketView", "petAnalysis", "traderPanel")
        self.expect_refresh(viewer_stream, "marketView", "petAnalysis")
        after = self.read(seller, expired_path)
        self.assertEqual(after["pet"], before)
        self.assertEqual(after["activeListings"], [dict(first, isActive=True)])

        duplicate, error = self.listing(seller, {"petId": "expired", "askingPrice": 65})
        self.assertEqual((duplicate, error["code"]), (409, "listing_already_active"))
        with self.send(seller, "/test/listing-refresh-barrier", method="POST"):
            pass
        self.expect_refresh(seller_stream, "leaderboard")
        self.expect_refresh(viewer_stream, "leaderboard")

        self.assertEqual(self.listing(seller, {"petId": "fresh", "askingPrice": 5})[0], 201)
        first_path = "/test/listing/" + first["listingId"]
        self.assertTrue(self.read(seller, first_path + "/false", "POST"))
        self.assertEqual(self.read(seller, expired_path)["activeListings"], [dict(first, isActive=True)])
        self.assertTrue(self.read(seller, first_path + "/true", "POST"))
        self.assertEqual(self.read(seller, expired_path)["activeListings"], [])
        self.assertEqual(self.read(seller, first_path), dict(first, isActive=False))
        status, second = self.listing(seller, {"petId": "expired", "askingPrice": 65})
        self.assertEqual(status, 201)
        self.assertNotEqual(first["listingId"], second["listingId"])
        self.assertGreaterEqual(datetime.fromisoformat(second["listedAt"]), datetime.fromisoformat(first["listedAt"]))
        self.assertFalse(self.read(seller, first_path + "/true", "POST"))
        self.assertEqual(self.read(seller, expired_path),
                         {"activeListings": [dict(second, isActive=True)], "pet": before})
        self.assertEqual(self.read(seller, "/test/listings/trader-a").index("expired"), 0)

    def test_concurrent_requests_leave_one_active_listing(self):
        sellers = (self.sign_in("a"), self.sign_in("a"))
        with ThreadPoolExecutor(max_workers=2) as pool:
            outcomes = list(pool.map(lambda browser: self.listing(browser, {"petId": "race", "askingPrice": 1}),
                                     sellers))
        self.assertEqual(sorted(status for status, _ in outcomes), [201, 409])
        winner = next(payload for status, payload in outcomes if status == 201)
        state = self.read(sellers[0], "/test/listing-state/race")
        self.assertEqual(state["activeListings"], [dict(winner, isActive=True)])
        with closing(sqlite3.connect(self.database)) as connection, connection:
            with self.assertRaises(sqlite3.IntegrityError):
                connection.execute(
                    "INSERT INTO Listings SELECT 'duplicate', PetId, SellerId, AskingPrice, ListedAt, 1"
                    " FROM Listings WHERE ListingId = ?", (winner["listingId"],))


if __name__ == "__main__":
    unittest.main()

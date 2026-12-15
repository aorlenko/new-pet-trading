"""Verify the notification feature in a temporary backend with a disposable producer."""

import json
import re
import shutil
import subprocess
import tempfile
import unittest
from http.cookiejar import CookieJar
from pathlib import Path
from queue import Empty, Queue
from threading import Thread
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


FIXTURE = Path(__file__).with_name("BidNoticeScenario.cs.txt")
BACKEND = FIXTURE.resolve().parents[4]
FEED = "/api/v1/me/notifications"


class NotificationFeedTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        folder = Path(temp.name)
        source = folder / "backend"
        shutil.copytree(BACKEND, source, ignore=shutil.ignore_patterns(
            "bin", "obj", "*.db", "*.db-*", "*.sqlite", "*.sqlite-*"))
        shutil.copyfile(FIXTURE, source / "BidNoticeScenario.cs")
        subprocess.run(["dotnet", "build", "--nologo"], cwd=source, check=True, timeout=120)
        app = subprocess.Popen([
            "dotnet", str(source / "bin/Debug/net10.0/TradingPets.Api.dll"),
            "--urls", "http://127.0.0.1:0",
            "--ConnectionStrings:TradingPets", f"Data Source={folder / 'feed.db'}",
        ], cwd=source, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        cls.addClassCleanup(cls.stop_app, app)
        started = Queue()
        recent = []

        def watch():
            for line in app.stdout:
                match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", line)
                if match:
                    started.put(match[1])
                recent.append(line)
                del recent[:-20]
            started.put(None)

        Thread(target=watch, daemon=True).start()
        try:
            cls.base_url = started.get(timeout=30)
        except Empty:
            cls.base_url = None
        if not cls.base_url:
            raise RuntimeError("The disposable backend did not start.\n" + "".join(recent))

    @staticmethod
    def stop_app(app):
        app.terminate()
        try:
            app.wait(timeout=10)
        except subprocess.TimeoutExpired:
            app.kill()
            app.wait(timeout=10)
        app.stdout.close()

    def request(self, browser, path, *, method="GET", body=None, headers=None):
        headers = dict(headers or {})
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        return browser.open(Request(self.base_url + path, data=data, headers=headers, method=method), timeout=5)

    def sign_in(self, letter):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        with self.request(browser, "/api/v1/identity/session", method="POST", body={
            "username": f"trader-{letter}", "password": f"pet-{letter}",
        }) as response:
            self.assertEqual(json.load(response)["traderId"], f"trader-{letter}")
        return browser

    def feed(self, browser, path=FEED, headers=None):
        with self.request(browser, path, headers=headers) as response:
            self.assertEqual(response.headers["Cache-Control"], "no-store")
            data = json.load(response)
        self.assertEqual(set(data), {"notifications"})
        return data["notifications"]

    def stream(self, browser):
        response = self.request(browser, "/api/v1/refresh")
        self.addCleanup(response.close)
        self.assertEqual(response.readline().rstrip(), b": connected")
        self.assertEqual(response.readline().strip(), b"")
        return response

    def expect_refresh(self, stream, selector):
        self.assertEqual(stream.readline().rstrip(), b"event: refresh")
        self.assertEqual(json.loads(stream.readline().removeprefix(b"data: ")), {"resources": [selector]})
        self.assertEqual(stream.readline().strip(), b"")

    def assert_notice(self, notice, kind, price, counterparty, message):
        notification_id = notice["notificationId"]
        self.assertIsInstance(notification_id, str)
        self.assertTrue(notification_id)
        self.assertEqual(notice, {
            "notificationId": notification_id, "kind": kind, "price": price,
            "pet": {"petId": "poodle-1", "breed": "Poodle"},
            "counterparty": counterparty, "message": message,
        })

    def test_private_feed_commit_rollback_and_refresh(self):
        with self.assertRaises(HTTPError) as rejected:
            self.request(build_opener(), FEED, headers={"Cookie": "trading-pets-session=invalid"})
        with rejected.exception as response:
            self.assertEqual((response.code, response.read()), (401, b""))

        seller, buyer, other = (self.sign_in(letter) for letter in "abc")
        streams = [self.stream(browser) for browser in (seller, buyer, other)]
        for browser in (seller, buyer, other):
            self.assertEqual(self.feed(browser), [])

        with self.request(seller, "/api/v1/test/notices/false", method="POST") as response:
            self.assertEqual(json.load(response), ["trader-a", "trader-b"])
        with self.request(seller, "/api/v1/test/refresh-barrier", method="POST"):
            pass
        for browser, stream in zip((seller, buyer, other), streams):
            self.expect_refresh(stream, "marketView")
            self.assertEqual(self.feed(browser), [])

        with self.request(seller, "/api/v1/test/notices/true", method="POST") as response:
            self.assertEqual(json.load(response), ["trader-a", "trader-b"])
        for stream in streams[:2]:
            self.expect_refresh(stream, "notifications")
        seller_feed = self.feed(seller)
        buyer_feed = self.feed(buyer)
        with self.request(seller, "/api/v1/test/refresh-barrier", method="POST"):
            pass
        for stream in streams:
            self.expect_refresh(stream, "marketView")

        expected_seller = [
            ("bidReceived", 50, "Trader B", "Trader B bid $50 on your Poodle."),
            ("bidAccepted", 50, "Trader B", "You accepted Trader B's $50 bid on your Poodle."),
            ("bidWithdrawn", 49, "Trader B", "Trader B withdrew their $49 bid on your Poodle."),
        ]
        expected_buyer = [
            ("bidHighest", 50, "Trader A", "Your $50 bid on Trader A's Poodle is currently highest."),
            ("bidAccepted", 50, "Trader A", "Trader A accepted your $50 bid on the Poodle."),
            ("bidRejected", 40, "Trader A", "Your $40 bid on the Poodle was rejected because Trader A withdrew the listing."),
            ("bidOutbid", 40.25, "Trader C", "Your $40.25 bid on the Poodle was outbid by Trader C."),
            ("bidRejected", 42, "Trader A", "Trader A rejected your $42 bid on the Poodle."),
        ]
        for feed, expected in ((seller_feed, expected_seller), (buyer_feed, expected_buyer)):
            for notice, fields in zip(feed, expected, strict=True):
                self.assert_notice(notice, *fields)
        combined = seller_feed + buyer_feed
        self.assertEqual(len({notice["notificationId"] for notice in combined}), len(combined))
        self.assertEqual(self.feed(seller, FEED + "?traderId=trader-b", {"X-Trader-Id": "trader-b"}), seller_feed)
        self.assertEqual(self.feed(other, FEED + "?traderId=trader-a"), [])


if __name__ == "__main__":
    unittest.main()

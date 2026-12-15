"""Verify the running stream with the temporary publisher described in README.md."""

import json
import sys
import unittest
from http.cookiejar import CookieJar
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


class RefreshTest(unittest.TestCase):
    def request(self, browser, path, method="GET", body=None, headers=None):
        headers = dict(headers or {})
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        request = Request(f"{BASE_URL}/api/v1/{path}", data=data, headers=headers, method=method)
        return browser.open(request, timeout=5)

    def sign_in(self, letter):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        with self.request(browser, "identity/session", "POST", {
            "username": f"trader-{letter}",
            "password": f"pet-{letter}",
        }) as response:
            self.assertEqual(json.load(response)["traderId"], f"trader-{letter}")
        return browser

    def open_stream(self, browser):
        response = self.request(browser, "refresh?traderId=trader-a", headers={"X-Trader-Id": "trader-a"})
        self.addCleanup(response.close)
        self.assertEqual(response.headers.get_content_type(), "text/event-stream")
        self.assertEqual(response.headers["Cache-Control"], "no-store")
        while line := response.readline().rstrip():
            self.assertTrue(line.startswith(b":"))
        return response

    def read_event(self, stream):
        self.assertEqual(stream.readline().rstrip(), b"event: refresh")
        data = stream.readline()
        self.assertTrue(data.startswith(b"data: "))
        self.assertEqual(stream.readline().strip(), b"")
        return json.loads(data.removeprefix(b"data: "))

    def test_requires_trader_session(self):
        with self.assertRaises(HTTPError) as rejected:
            self.request(build_opener(), "refresh?traderId=trader-a", headers={"X-Trader-Id": "trader-a"})
        self.assertEqual(rejected.exception.code, 401)
        rejected.exception.close()

    def test_mixed_audiences_receive_only_their_selectors(self):
        trader_a = self.sign_in("a")
        trader_b = self.sign_in("b")
        first = self.open_stream(trader_a)
        second = self.open_stream(trader_b)
        with self.request(trader_a, "test/refresh", "POST") as response:
            self.assertEqual(response.status, 204)
        self.assertEqual(self.read_event(first), {
            "resources": ["traderPanel", "leaderboard", "petLifecycle"],
        })
        self.assertEqual(self.read_event(second), {"resources": ["leaderboard"]})


if __name__ == "__main__":
    BASE_URL = sys.argv.pop(1).rstrip("/")
    unittest.main()

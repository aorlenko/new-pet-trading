"""Verify the exercise accounts through the running HTTP application."""

import json
import sys
import unittest
from http.cookiejar import CookieJar
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener


SESSION_PATH = "/api/v1/identity/session"


class IdentityTest(unittest.TestCase):
    def request(self, browser, method="GET", path=SESSION_PATH, body=None, headers=None):
        headers = dict(headers or {})
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        request = Request(f"{BASE_URL}{path}", data=data, headers=headers, method=method)
        try:
            response = browser.open(request, timeout=5)
        except HTTPError as error:
            response = error
        with response:
            payload = response.read()
            return response.status, response.headers, json.loads(payload) if payload else None

    def assert_sign_in(self, browser, letter):
        trader_id = f"trader-{letter}"
        status, headers, trader = self.request(browser, "POST", body={
            "username": trader_id,
            "password": f"pet-{letter}",
            "traderId": "caller-supplied",
        })
        self.assertEqual(status, 200)
        cookie = headers["Set-Cookie"]
        self.assertIsNotNone(cookie)
        self.assertTrue(all(attribute in cookie.lower() for attribute in (
            "httponly", "samesite=strict", "path=/api",
        )), "Expected HttpOnly, SameSite=Strict and /api cookie scope")
        self.assertIn("no-store", headers["Cache-Control"])
        self.assertEqual(trader, {"traderId": trader_id, "displayName": f"Trader {letter.upper()}"})
        return trader

    def test_each_account_keeps_its_identity_across_requests_and_sign_ins(self):
        for letter in "abc":
            with self.subTest(account=letter):
                browser = build_opener(HTTPCookieProcessor(CookieJar()))
                trader = self.assert_sign_in(browser, letter)
                status, headers, current = self.request(
                    browser,
                    path=f"{SESSION_PATH}?traderId=caller-supplied",
                    headers={"X-Trader-Id": "caller-supplied", "Accept": "text/event-stream"},
                )
                self.assertEqual((status, current), (200, trader))
                self.assertIn("no-store", headers["Cache-Control"])
                self.assertEqual(self.request(browser, "DELETE")[0], 204)
                self.assertEqual(self.request(browser)[0], 401)
                self.assertEqual(self.assert_sign_in(browser, letter), trader)

    def test_untrusted_credentials_and_ids_do_not_establish_identity(self):
        browser = build_opener(HTTPCookieProcessor(CookieJar()))
        for body in (
            {"username": "trader-a", "password": "pet-b"},
            {"username": "trader-unknown", "password": "pet-a"},
            {"traderId": "trader-a"},
        ):
            status, headers, trader = self.request(browser, "POST", body=body)
            self.assertEqual((status, trader), (401, None))
            self.assertIsNone(headers.get("Set-Cookie"))
        status, headers, trader = self.request(
            browser,
            path=f"{SESSION_PATH}?traderId=trader-a",
            headers={"X-Trader-Id": "trader-a", "Cookie": "trading-pets-session=invalid"},
        )
        self.assertEqual((status, trader), (401, None))
        self.assertIsNone(headers.get("Location"))

    def test_switching_accounts_replaces_only_that_browsers_session(self):
        first = build_opener(HTTPCookieProcessor(CookieJar()))
        second = build_opener(HTTPCookieProcessor(CookieJar()))
        before = self.assert_sign_in(first, "a")
        self.assert_sign_in(second, "a")
        after = self.assert_sign_in(first, "b")
        self.assertNotEqual(before, after)
        self.assertEqual(self.request(first)[2], after)
        self.assertEqual(self.request(second)[2], before)


if __name__ == "__main__":
    BASE_URL = sys.argv.pop(1).rstrip("/")
    unittest.main()

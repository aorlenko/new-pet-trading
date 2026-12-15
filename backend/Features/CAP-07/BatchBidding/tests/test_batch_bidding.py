"""Verify the public batch endpoint with the existing placement scenario and refresh recorder."""

import sqlite3
import sys
from contextlib import closing
from pathlib import Path
from urllib.request import build_opener

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "BidPlacement" / "tests"))
import test_bid_placement as placement


class BatchBiddingTest(placement.BidPlacementTest):
    def entry(self, pet, amount):
        return {"listingId": self.listings[pet], "amount": amount}

    def submit(self, bids, trader="c"):
        browser = self.traders[trader] if trader else build_opener()
        return self.request(browser, "/api/v1/bids/batch", {"bids": bids})

    def snapshot(self):
        with closing(sqlite3.connect(self.database)) as database:
            return (
                database.execute("SELECT * FROM Bids ORDER BY BidId").fetchall(),
                database.execute("SELECT * FROM TraderCashPositions ORDER BY TraderId").fetchall(),
                database.execute("SELECT * FROM BidNotices ORDER BY NotificationId").fetchall(),
            )

    def assert_refused(self, result, status, code, index=None):
        actual_status, error = result
        self.assertEqual(actual_status, status, error)
        self.assertEqual(error.pop("code"), code)
        if index is not None:
            self.assertEqual(error.pop("bidIndex"), index)
        self.assertTrue(error.pop("message"))
        self.assertEqual(error, {})

    def test_batch_commits_replacements_and_new_bids_in_request_order(self):
        _, incumbent = self.place("b", "second", 40)
        self.refresh()
        status, response = self.submit([self.entry("second", 60), self.entry("first", 40)])
        self.assertEqual(status, 201, response)
        created = response["bids"]
        self.assertEqual(len(created), 2)
        self.assertNotEqual(created[0]["bidId"], created[1]["bidId"])
        for bid, pet, amount in zip(created, ("second", "first"), (60, 40)):
            self.assertEqual(bid, {"bidId": bid["bidId"], "listingId": self.listings[pet],
                                   "petId": pet, "amount": amount, "status": "active"})
            self.assertEqual(self.active("a", pet)[1]["bidId"], bid["bidId"])
        self.assertCountEqual(self.own("c"), created)
        self.assertEqual(self.own("b"), [dict(incumbent, status="outbid")])
        self.assertEqual(self.cash("b"), (100, 0))
        self.assertEqual(self.cash("c"), (0, 100))
        self.assertEqual([notice["kind"] for notice in self.feed("b")], ["bidHighest", "bidOutbid"])
        self.assertEqual([notice["kind"] for notice in self.feed("c")], ["bidHighest", "bidHighest"])
        self.assertEqual(self.refresh(), [{
            "trader-a": ["Leaderboard", "Notifications", "SellerActiveBid"],
            "trader-b": ["Leaderboard", "Notifications", "OwnBids", "TraderPanel"],
            "trader-c": ["Leaderboard", "Notifications", "OwnBids", "TraderPanel"],
        }])

    def test_refused_entries_leave_rows_locks_notices_and_refresh_unchanged(self):
        self.assertEqual(self.place("b", "second", 40)[0], 201)
        self.assertEqual(self.place("c", "third", 20)[0], 201)
        self.refresh()
        original = self.snapshot()
        first = self.entry("first", 40)
        cases = [
            ([first, {"listingId": "missing", "amount": 30}], "c", 404, "listing_not_found", 1),
            ([first, self.entry("second", 39)], "c", 409, "below_active_bid", 1),
            ([first, self.entry("second", 40)], "c", 409, "equal_to_active_bid", 1),
            ([first, self.entry("second", 41)], "c", 422, "insufficient_available_cash", None),
            ([first, self.entry("first", 45)], "c", 400, "invalid_batch", None),
            ([first], "c", 400, "invalid_batch", None),
            ([first, self.entry("second", 45)], "a", 403, "own_pet", 0),
        ]
        for entries, buyer, status, code, index in cases:
            with self.subTest(code=code, entries=entries):
                self.assert_refused(self.submit(entries, buyer), status, code, index)
                self.assertEqual(self.snapshot(), original)
                self.assertEqual(self.refresh(), [])

    def test_request_validation_and_authentication(self):
        first = self.entry("first", 40)
        second = self.entry("second", 45)
        original = self.snapshot()
        self.assert_refused(self.submit([first, second], trader=None), 401, "trader_credentials_required")
        for body in (b"{", b'{"bids":null}', b'{"bids":[],"bids":[]}', b'{"bids":[],"buyerId":"trader-a"}'):
            with self.subTest(body=body):
                result = self.request(self.traders["c"], "/api/v1/bids/batch", raw=body)
                self.assert_refused(result, 400, "invalid_request")
        for entry in (None, {}, dict(second, amount="45"), dict(second, amount=-1),
                      dict(second, amount=None), dict(second, listingId=" "), dict(second, unknown=True)):
            with self.subTest(entry=entry):
                self.assert_refused(self.submit([first, entry]), 400, "invalid_request", 1)
        self.assertEqual(self.snapshot(), original)
        self.assertEqual(self.refresh(), [])

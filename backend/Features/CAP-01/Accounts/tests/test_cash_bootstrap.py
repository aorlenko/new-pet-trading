"""Verify local startup and restart against a disposable SQLite database."""

import os
from contextlib import closing
from decimal import Decimal
from pathlib import Path
import sqlite3
import sys
import tempfile
import unittest
from unittest.mock import patch
from urllib.request import urlopen

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "ReferenceData" / "tests"))
from test_bootstrap import running_backend


FUNDING = {
    "Accounts__StartingCash__trader-a": "200",
    "Accounts__StartingCash__trader-b": "80.50",
    "Accounts__StartingCash__trader-c": "35",
}


def read_cash(connection):
    rows = connection.execute(
        "SELECT TraderId, AvailableCash, LockedCash FROM TraderCashPositions"
    )
    return {trader_id: (Decimal(available), Decimal(locked)) for trader_id, available, locked in rows}


class CashBootstrapTest(unittest.TestCase):
    def test_create_funded_accounts_and_preserve_saved_cash_after_restart(self):
        expected = {
            "trader-a": (Decimal("200"), Decimal("0")),
            "trader-b": (Decimal("80.50"), Decimal("0")),
            "trader-c": (Decimal("35"), Decimal("0")),
        }
        with tempfile.TemporaryDirectory() as directory:
            database = Path(directory) / "trading-pets.db"
            with patch.dict(os.environ, FUNDING), running_backend(API_DLL, database) as url:
                with urlopen(f"{url}/health/ready", timeout=5) as response:
                    self.assertEqual(response.status, 200)
                with closing(sqlite3.connect(database)) as connection, connection:
                    self.assertEqual(read_cash(connection), expected)
                    with self.assertRaises(sqlite3.IntegrityError):
                        connection.execute("UPDATE TraderCashPositions SET LockedCash = '-1'")
                    connection.execute(
                        "UPDATE TraderCashPositions SET AvailableCash = '125.25', LockedCash = '50' "
                        "WHERE TraderId = 'trader-a'"
                    )

            expected["trader-a"] = (Decimal("125.25"), Decimal("50"))
            changed_funding = dict.fromkeys(FUNDING, "999")
            with patch.dict(os.environ, changed_funding), running_backend(API_DLL, database):
                with closing(sqlite3.connect(database)) as connection:
                    self.assertEqual(read_cash(connection), expected)

    def test_unfunded_database_starts_at_zero(self):
        with tempfile.TemporaryDirectory() as directory, patch.dict(os.environ):
            for key in FUNDING:
                os.environ.pop(key, None)
            database = Path(directory) / "trading-pets.db"
            with running_backend(API_DLL, database), closing(sqlite3.connect(database)) as connection:
                self.assertEqual(
                    read_cash(connection),
                    {trader: (Decimal("0"), Decimal("0")) for trader in ("trader-a", "trader-b", "trader-c")},
                )


if __name__ == "__main__":
    API_DLL = Path(sys.argv.pop(1)).resolve(strict=True)
    unittest.main()

# Trader cash positions

The backend creates one position for each of the three local Trader IDs after migrations. Starting cash is in dollars and applies when a position is first created. An omitted setting starts that Trader at $0, and every new position starts with $0 locked. Use a fresh project name for each disposable scenario so Compose creates a separate SQLite volume.

| Trader ID | Backend configuration key | Compose override variable |
| --- | --- | --- |
| `trader-a` | `Accounts:StartingCash:trader-a` | `TRADER_A_STARTING_CASH` |
| `trader-b` | `Accounts:StartingCash:trader-b` | `TRADER_B_STARTING_CASH` |
| `trader-c` | `Accounts:StartingCash:trader-c` | `TRADER_C_STARTING_CASH` |

Use the following PowerShell commands from the repository root to fund a fresh example for the two-Labrador scenario. For a backend launched outside Compose, set the configuration keys directly, using double underscores in place of colons for environment variables.

```powershell
$env:TRADER_A_STARTING_CASH = '200'
$env:TRADER_B_STARTING_CASH = '80.50'
$env:TRADER_C_STARTING_CASH = '35'
$composeFiles = @('-f', 'compose.yaml', '-f', 'backend/Features/CAP-01/Accounts/compose.accounts.yaml')
docker compose -p trader-cash-example @composeFiles up --build
```

In another terminal, copy the SQLite file for read-only inspection using `docker compose -p trader-cash-example cp backend:/app/data/trading-pets.db ./trader-cash-example.sqlite`. In a SQLite shell, run `SELECT TraderId, AvailableCash, LockedCash FROM TraderCashPositions ORDER BY TraderId`. After changing a balance through a local caller, restart the backend to verify the change survives. When the disposable scenario is finished, `docker compose -p trader-cash-example down -v` removes its containers and volume.

Resolve `TraderCashOperations` in the same scope as `TradingPetsDbContext`. Start a transaction before inspecting or mutating cash. Debit uses available cash, lock moves available cash into locked cash, release reverses a lock, and settlement moves the accepted amount from the buyer's locked cash to the seller's available cash. Each operation takes a positive dollar amount and returns `false` when the required cash is insufficient. The caller authorizes the command and verifies the active bid and its reservation. Record the bid's acceptance in the same transaction so an already accepted bid cannot consume funds reserved for another bid.

Save changes and commit the transaction with the rest of the trade. Dispose the scope after rollback before retrying.

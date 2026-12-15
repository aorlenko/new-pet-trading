# Trading Pets

## Run locally

Install and start Docker with the Compose plugin. The images supply the backend and frontend runtimes. From the repository root, run `docker compose up --build`.

| URL | What to check |
| --- | --- |
| http://localhost:5173/ | Trader workspace on the frontend's loopback port 5173 |
| http://localhost:5173/health/ready | Backend readiness through the frontend proxy |
| http://localhost:5173/api/v1/identity/session | `POST` to sign in, `GET` for the active Trader, `DELETE` to sign out |
| http://localhost:5173/api/v1/refresh | Authenticated server-sent events (SSE) |
| http://localhost:5173/api/v1/pet-dictionary and http://localhost:5173/api/v1/new-supply | Authenticated breed dictionary and remaining stock |

Compose sets `ASPNETCORE_HTTP_PORTS=8080` on the backend. The backend port is internal to Compose. The frontend proxies `/api` and `/health` to `BACKEND_PROXY_TARGET=http://backend:8080`, so browser requests and the session cookie use the frontend origin.

Choose Trader A (`trader-a`), Trader B (`trader-b`) or Trader C (`trader-c`) in the workspace and enter the corresponding exercise password from the [local identity guide](backend/Identity/README.md). Switching Traders in one browser context ends the current session and clears its views and refresh stream. Use separate browser profiles to keep multiple Traders signed in at once.

### Storage, bootstrap and valuation

- Compose sets `ConnectionStrings__TradingPets` to `Data Source=/app/data/trading-pets.db`. The `sqlite-data` named volume mounts at `/app/data` and preserves the database across restarts, rebuilds and ordinary `docker compose down` followed by `up`. To inspect a copy, run `docker compose cp backend:/app/data/trading-pets.db ./trading-pets.db`. Use `docker compose down --volumes` only when you intend to delete that project's data.
- On backend startup, migrations run before bootstrap. The [versioned breed dictionary](backend/ReferenceData/BreedDictionaryV1.cs) is loaded from code. Bootstrap fills missing breed and supply rows and starts each breed with three available pets. Subsequent startups preserve existing stock, including sold-out breeds.
- Supply starting cash when initializing a fresh trading example. Scenario amounts are examples, and the account initializer uses explicit startup configuration. Omitted starting cash defaults to zero. Follow the [Trader cash setup](backend/Features/CAP-01/Accounts/README.md) before the database creates the accounts. Changing the settings later leaves existing balances intact.
- One backend instance hosts the valuation scheduler. `ValuationScheduler:IntervalSeconds` defaults to `60`. To override it, set `ValuationScheduler__IntervalSeconds` to a positive number of seconds in the backend environment, for example through a local Compose override.

## Add a capability

1. **Contract.** Add or extend `contracts/v1/capabilities/CAP-xx.yaml` with the OpenAPI operations, schemas and examples, including refresh examples as applicable. Shared definitions live under `contracts/v1/shared/`. With the .NET 10 SDK, run `dotnet run --project contracts/tools/TradingPets.Contracts.csproj` and inspect `contracts/tools/obj/composed/openapi.yaml`. The [composer](contracts/v1/README.md) discovers fragments automatically.
2. **Backend.** Put the implementation under `backend/Features/CAP-xx/`. Add a parameterless `IBackendFeature` implementation for service registrations and endpoint mappings. The host discovers it at startup. Apply the Trader authorization policy and scope private reads to the active Trader.
3. **Persistence.** Keep parameterless `IEntityTypeConfiguration<T>` mappings beside the backend feature. `TradingPetsDbContext` discovers them in the API assembly. Keep migrations and any model snapshot with their owning capability and call `AddCapabilityMigrations<TContext>` from the feature with a stable unique migration name and prerequisite contexts as needed.
4. **Frontend.** Default-export a `FeatureContribution` from `frontend/src/features/CAP-xx/index.ts` to register a route or shell contribution through [build-time discovery](frontend/src/featureRegistry.ts). For authenticated Trader views and row actions, export a `TraderFeature` with `traderWorkspace` registrations and use the [workspace hooks](frontend/src/features/CAP-01/Workspace/README.md). Keep live bindings in the owning feature's `integration/` directory and discover them from its entry.
5. **Refresh.** Use the [shared refresh contract and selectors](contracts/v1/shared/refresh.yaml). After a successful commit, call `IRefreshPublisher.PublishCommitted` with the affected selectors. Use `RefreshSignal.ForTraders` for private updates. Register the affected HTTP reads through the workspace query hook or the [shared subscriber](frontend/src/refresh/README.md). The SSE `resources` array signals which reads to refetch. Reconnecting refetches all registered reads for the active Trader.

For contract-only frontend work, derive types and UI states from the composed OpenAPI schemas and examples. Point bindings at the real same-origin API and show an unavailable state until a live binding exists. Use examples for manual review and keep them out of the running app. There is no mock service.

## Manual workspace check

The exercise uses manual local scenario verification. Keep delivery local, without CI/CD, deployment or remote publication.

1. Start Compose and open the workspace and readiness URLs above. Check the backend configuration and the SQLite volume, then sign in and confirm the dictionary and initial stock against the bootstrap data on a fresh volume.
2. Sign in as each Trader and check the active identity. In the browser's Network panel, confirm one authenticated refresh stream. Switch accounts and verify the previous stream closes and the previous Trader's views clear. Reconnect and verify that registered reads refetch for the active Trader.
3. For the final funded trading workspace check, use a fresh database and the [Trader cash setup](backend/Features/CAP-01/Accounts/README.md) before startup. Confirm each Trader starts with the configured cash before walking through the trading scenarios. Restart the backend and confirm existing stock and balances persist.

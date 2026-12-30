# Regression checks

Install the .NET 10 SDK for backend and contract checks. From the repository root run

    dotnet build backend
    dotnet test tests/Backend
    dotnet run --project contracts/tools
    dotnet test tests/Contracts

Each backend case launches a local Kestrel process on a dynamic port with a
temporary SQLite database and independent session cookies. Cases run the shipped
backend build by default. `Host.TestEndpoints` selects the tests/Api project,
which compiles the backend sources with test-only endpoints. Only cases that
inspect publish calls use `Host.RecordRefresh` to replace the publisher.
The production project does not include these fixtures.

The backend project loads `tests/Backend/backend.runsettings` so a run that
matches no tests fails locally and in CI. Keep the EF Core SQLite version
aligned with backend/TradingPets.Api.csproj. The default valuation check waits for a real
one-minute tick. Use `dotnet test tests/Backend --filter FullyQualifiedName~Purchase`
to run just the purchase cases.

Contract cases compose temporary capability fragments using the built contract
tool. They check both the generated YAML and diagnostics on invalid input.

Browser checks use Node and Chromium. Follow [the Playwright instructions](../frontend/e2e/README.md).
For direct JavaScript checks, run from frontend with Node 22.12 or later.

    npm ci
    npm run build
    node --experimental-strip-types --test "**/*.test.mjs"

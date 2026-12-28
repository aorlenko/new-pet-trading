# Browser tests

Install the .NET 10 SDK and run from frontend with a Node version supported by package.json.

    npm ci
    npm run e2e:install
    npm run e2e
    npm run e2e:report

Repeat the install step when Playwright changes. On a minimal Linux runner,
use npx playwright install --with-deps chromium --only-shell for OS dependencies.

The suite starts and stops its own Vite server on 127.0.0.1:4173 and refuses
to reuse an occupied port. Set E2E_PORT to a distinct free port in each
concurrent worktree. For example, in PowerShell use $env:E2E_PORT = "4181".
The backend proxy is disabled. Stub API calls with Page.RouteAsync and synthetic
fixtures for flows that need data.

Write browser interactions and assertions in tests/Browser/Program.cs using
Microsoft.Playwright. Keep its version aligned with the frontend Playwright
package. Register each case in a *.spec.ts launcher here using runBrowserCase
so both viewports and the JSON reporter run the C# checks. Prefer role-based locators and assertions on
visible behavior. Run one file on one viewport with

    npm run e2e -- navigation.spec.ts --project=mobile

Each test gets a fresh browser context. The navigation example attaches a
screenshot to the HTML report on both viewports. On failure the C# runner saves a
trace and screenshot. Reports are local, may include page or
network data, and can be replaced on the next run. Inspect before sharing.

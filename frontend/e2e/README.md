# Browser tests

Run from frontend with a Node version supported by package.json.

    npm ci
    npm run e2e:install
    npm run e2e
    npm run e2e:report

Repeat the install step when Playwright changes. On a minimal Linux runner,
use npx playwright install --with-deps chromium --only-shell for OS dependencies.

The suite starts and stops its own Vite server on 127.0.0.1:4173 and refuses
to reuse an occupied port. Set E2E_PORT to a distinct free port in each
concurrent worktree. For example, in PowerShell use $env:E2E_PORT = "4181".
The backend proxy is disabled. Stub API calls with `page.route` and synthetic
fixtures for flows that need data.

Write scenarios in `*.spec.ts` with the native Playwright `page` fixture.
Prefer role-based locators and assertions on visible behavior. Tests run on
desktop and mobile Chromium. Run one file on one viewport with

    npm run e2e -- navigation.spec.ts --project=mobile

Each test gets a fresh browser context. Use `testInfo.attach` with a PNG buffer
to include a named screenshot in the report on each viewport. Playwright
keeps screenshots and traces for failed tests. For machine-readable results run

    npm run e2e -- --reporter=json

Reports are local, may include page or network data, and can be replaced on
the next run. Inspect before sharing.

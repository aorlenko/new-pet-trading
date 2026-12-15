import assert from "node:assert/strict";
import { after, test } from "node:test";
import { fileURLToPath } from "node:url";
import { createElement } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { createServer } from "vite";

const server = await createServer({
  root: fileURLToPath(new URL("../../../../../", import.meta.url)),
  server: { middlewareMode: true, ws: false },
  appType: "custom",
});
after(() => server.close());

test("the discovered workspace view starts loading with the live binding", async () => {
  const { default: feature } = await server.ssrLoadModule("/src/features/CAP-09/index.ts");
  const { WorkspaceSessionContext } = await server.ssrLoadModule(
    "/src/features/CAP-01/Workspace/session.ts",
  );
  const [view] = feature.traderWorkspace.views;
  assert.equal(view.resource, "leaderboard");
  const session = {
    trader: { traderId: "trader-a", displayName: "Trader A" },
    signal: new AbortController().signal,
  };
  const html = renderToStaticMarkup(
    createElement(WorkspaceSessionContext.Provider, { value: session }, createElement(view.Component)),
  );
  assert.match(html, /<p role="status">Loading leaderboard/);
});

test("the contract examples show all three Traders with only their names and dollar totals", async () => {
  const { LeaderboardTable } = await server.ssrLoadModule(
    "/src/features/CAP-09/Leaderboard/Leaderboard.tsx",
  );
  const entries = [
    { traderName: "Trader B", totalPortfolioValue: 500 },
    { traderName: "Trader C", totalPortfolioValue: 450 },
    { traderName: "Trader A", totalPortfolioValue: 470 },
  ];
  const render = () => renderToStaticMarkup(createElement(LeaderboardTable, { entries }));
  const readRows = html => Array.from(
    html.matchAll(/<tr><th scope="row">([^<]+)<\/th><td>([^<]+)<\/td><\/tr>/g),
    row => row.slice(1),
  );
  const initial = render();
  assert.match(initial, /<thead><tr><th scope="col">Trader<\/th><th scope="col">Portfolio total<\/th><\/tr><\/thead>/);
  assert.deepEqual(readRows(initial), [
    ["Trader B", "$500.00"], ["Trader C", "$450.00"], ["Trader A", "$470.00"],
  ]);
  entries[2].totalPortfolioValue = 480;
  assert.deepEqual(readRows(render()), [
    ["Trader B", "$500.00"], ["Trader C", "$450.00"], ["Trader A", "$480.00"],
  ]);
});

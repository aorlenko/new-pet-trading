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
  // The missing-binding scenario must stay independent of installed integrations.
  plugins: [{
    name: "empty-optional-bindings",
    enforce: "pre",
    load(id) {
      if (id.includes("/features/CAP-04/integration/")) return "export default {}";
    },
  }],
});
after(() => server.close());

const { TraderPanelDetails } = await server.ssrLoadModule(
  "/src/features/CAP-04/Inventory/TraderPanel.tsx",
);
const { WorkspaceActionProvider } = await server.ssrLoadModule(
  "/src/features/CAP-01/Workspace/contributions.tsx",
);

const snapshot = {
  availableCash: 291,
  lockedCash: 15,
  totalPortfolioValue: 445,
  inventory: [
    {
      lifecycle: {
        petId: "poodle-4", breedId: "poodle", ageYears: 1.4, lifespanYears: 14,
        health: 100, desirability: 7.8, intrinsicValue: 77.22, expired: false,
      },
      marketValue: 40,
      activeListing: { listingId: "listing-2", askingPrice: 60 },
    },
    {
      lifecycle: {
        petId: "poodle-6", breedId: "poodle", ageYears: 0, lifespanYears: 14,
        health: 100, desirability: 9, intrinsicValue: 99, expired: false,
      },
      marketValue: 99,
    },
  ],
};

test("the registered traderPanel contribution is unavailable without an integration read", async () => {
  const { default: feature } = await server.ssrLoadModule("/src/features/CAP-04/index.ts");
  const { WorkspaceSessionContext } = await server.ssrLoadModule(
    "/src/features/CAP-01/Workspace/session.ts",
  );
  const [view] = feature.traderWorkspace.views;
  assert.equal(view.resource, "traderPanel");
  const session = {
    trader: { traderId: "trader-a", displayName: "Trader A" },
    signal: new AbortController().signal,
  };

  const html = renderToStaticMarkup(
    createElement(WorkspaceSessionContext.Provider, { value: session }, createElement(view.Component)),
  );
  assert.equal(html, "<p>Unavailable</p>");
});

test("the contract's two Poodles share one inventory with per-pet listing and action data", () => {
  const actionRows = [];
  function OwnerAction({ row }) {
    actionRows.push(row);
    return null;
  }
  const actions = [{ id: "owner-action", resource: "traderPanel", Component: OwnerAction }];
  const html = renderToStaticMarkup(
    createElement(WorkspaceActionProvider, { actions }, createElement(TraderPanelDetails, snapshot)),
  );

  assert.match(html, /Available cash<\/dt><dd>\$291\.00/);
  assert.match(html, /Locked cash<\/dt><dd>\$15\.00/);
  assert.match(html, /Total portfolio value<\/dt><dd>\$445\.00/);
  const rows = [...html.matchAll(/<li>(.*?)<\/li>/g)].map(([, row]) => row);
  assert.equal(rows.length, 2);
  assert.match(rows[0], /Ruby Frostglass.*<mark>Listed<\/mark>.*Asking price \$60\.00/);
  assert.match(rows[0], /Market value \$40\.00.*Intrinsic value<\/dt><dd>\$77\.22/);
  assert.match(rows[1], /Ruby Frostdrop/);
  assert.doesNotMatch(html, /poodle-4|poodle-6/);
  assert.doesNotMatch(rows[1], /Listed|Asking price/);
  assert.deepEqual(actionRows, [
    { resource: "traderPanel", petId: "poodle-4", listingId: "listing-2" },
    { resource: "traderPanel", petId: "poodle-6", listingId: undefined },
  ]);
});

test("every holding is rendered and an empty inventory retains its balances", () => {
  const inventory = Array.from({ length: 125 }, (_, index) => ({
    ...snapshot.inventory[1],
    lifecycle: { ...snapshot.inventory[1].lifecycle, petId: `poodle-${index}` },
  }));
  const fullHtml = renderToStaticMarkup(createElement(TraderPanelDetails, { ...snapshot, inventory }));
  assert.equal([...fullHtml.matchAll(/<li>/g)].length, 125);
  assert.match(fullHtml, /Nellie Hollypath/);

  const emptyHtml = renderToStaticMarkup(createElement(TraderPanelDetails, { ...snapshot, inventory: [] }));
  assert.match(emptyHtml, /You do not own any pets yet/);
  assert.match(emptyHtml, /Locked cash<\/dt><dd>\$15\.00/);
  assert.doesNotMatch(emptyHtml, /<li>/);
});

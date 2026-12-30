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
      if (id.includes("/features/CAP-05/integration/")) return "export default {}";
    },
  }],
});
after(() => server.close());

const { default: feature } = await server.ssrLoadModule("/src/features/CAP-05/index.ts");
const { ListingActions } = await server.ssrLoadModule(
  "/src/features/CAP-05/ListingActions/ListingActions.tsx",
);
const { TraderPanelDetails } = await server.ssrLoadModule(
  "/src/features/CAP-04/Inventory/TraderPanel.tsx",
);
const { WorkspaceActionProvider } = await server.ssrLoadModule(
  "/src/features/CAP-01/Workspace/contributions.tsx",
);
const { WorkspaceSessionContext } = await server.ssrLoadModule(
  "/src/features/CAP-01/Workspace/session.ts",
);

const session = {
  trader: { traderId: "trader-a", displayName: "Trader A" },
  signal: new AbortController().signal,
};
const pet = {
  lifecycle: {
    petId: "poodle-1", breedId: "poodle", ageYears: 14, lifespanYears: 14,
    health: 100, desirability: 9, intrinsicValue: 0, expired: true,
  },
  marketValue: 0,
};

function renderInventory(actions, inventory) {
  return renderToStaticMarkup(createElement(WorkspaceSessionContext.Provider, { value: session },
    createElement(WorkspaceActionProvider, { actions }, createElement(TraderPanelDetails, {
      inventory, availableCash: 60, lockedCash: 0, totalPortfolioValue: 60,
    })),
  ));
}

test("the discovered owner contribution leaves inventory intact when its bindings are absent", () => {
  const { rowActions } = feature.traderWorkspace;
  assert.equal(rowActions[0].resource, "traderPanel");
  const html = renderInventory(rowActions, [{ ...pet, activeListing: { listingId: "listing-1", askingPrice: 55 } }]);
  assert.match(html, /Sage Frostridge.*<mark>Listed<\/mark>.*\$55\.00/);
  assert.match(html, /Listing actions unavailable/);
  assert.doesNotMatch(html, /<form|<button/);
});

test("the same holding offers relisting after refresh removes its old badge", () => {
  const command = { resource: "traderPanel", execute: () => assert.fail("Rendering must not send requests") };
  const actions = [{
    id: "listing-test",
    resource: "traderPanel",
    Component: ({ row }) => createElement(ListingActions, { row, createListing: command, withdrawListing: command }),
  }];
  const listed = renderInventory(actions, [{ ...pet, activeListing: { listingId: "listing-1", askingPrice: 55 } }]);
  assert.match(listed, /Sage Frostridge.*<mark>Listed<\/mark>.*Withdraw listing/);
  assert.doesNotMatch(listed, /name="askingPrice"/);

  const withdrawn = renderInventory(actions, [pet]);
  assert.match(withdrawn, /Sage Frostridge.*Asking price \(USD\).*name="askingPrice".*List pet/);
  assert.doesNotMatch(withdrawn, /<mark>Listed|Withdraw listing/);
});

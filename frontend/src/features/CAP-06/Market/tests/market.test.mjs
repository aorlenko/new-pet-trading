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

const { Market, MarketListings, PetAnalysisDetails } = await server.ssrLoadModule(
  "/src/features/CAP-06/Market/Market.tsx",
);
const { WorkspaceSessionContext } = await server.ssrLoadModule(
  "/src/features/CAP-01/Workspace/session.ts",
);
const session = {
  trader: { traderId: "trader-c", displayName: "Trader C" },
  signal: new AbortController().signal,
};

function renderInWorkspace(Component, props) {
  return renderToStaticMarkup(
    createElement(WorkspaceSessionContext.Provider, { value: session }, createElement(Component, props)),
  );
}

test("discovers the market workspace view with its live listings binding", async () => {
  const { default: feature } = await server.ssrLoadModule("/src/features/CAP-06/index.ts");
  const [view] = feature.traderWorkspace.views;
  assert.equal(view.resource, "marketView");
  assert.match(renderInWorkspace(view.Component), /role="status">Loading market listings/);
  assert.equal(renderInWorkspace(Market), "<p>Market listings unavailable.</p>");
});

test("shows loading before the listings binding resolves", () => {
  const listings = { resource: "marketView", read: () => new Promise(() => {}) };
  assert.match(renderInWorkspace(Market, { listings }), /role="status">Loading market listings/);
});

test("preserves server order and shows listing-specific prices and stock", () => {
  // The CAP-06 newestFirst example in the composed contract.
  const listings = [
    {
      listing: { listingId: "listing-poodle-1", petId: "pet-poodle", askingPrice: 75 },
      breedName: "Poodle", mostRecentTradePrice: null, newSupplyCount: 2,
    },
    {
      listing: { listingId: "listing-bulldog-1", petId: "pet-bulldog", askingPrice: 50 },
      breedName: "Bulldog", mostRecentTradePrice: 45, newSupplyCount: 0,
    },
  ];
  const html = renderToStaticMarkup(
    createElement(MarketListings, { listings, selectedId: "listing-poodle-1", onSelect() {} }),
  );
  const rows = [...html.matchAll(/<li>(.*?)<\/li>/g)].map(([, row]) => row);
  assert.equal(rows.length, 2);
  assert.match(rows[0], /Sprout Swanflame.*Poodle.*\$75\.00.*No prior trade.*<dd>2<\/dd>.*aria-pressed="true"/);
  assert.match(rows[1], /Louie Rainglass.*Bulldog.*\$50\.00.*\$45\.00.*<dd>0<\/dd>.*aria-pressed="false"/);
  assert.match(renderToStaticMarkup(createElement(MarketListings, { listings: [] })), /No active listings/);
});

test("renders the supplied Poodle and expired Bulldog from the analysis contract", () => {
  const poodle = {
    breedName: "Poodle", maintenanceCost: 6,
    pet: {
      petId: "poodle-analysis", breedId: "poodle", ageYears: 2, lifespanYears: 14,
      health: 100, desirability: 9, intrinsicValue: 84.86, expired: false,
    },
  };
  const bulldog = {
    breedName: "Bulldog", maintenanceCost: 7,
    pet: {
      petId: "bulldog-expired", breedId: "bulldog", ageYears: 10, lifespanYears: 10,
      health: 70, desirability: 6, intrinsicValue: 0, expired: true,
    },
  };
  const render = example => renderToStaticMarkup(createElement(PetAnalysisDetails, example));
  assert.match(render(poodle), /2 years.*100%.*Desirability<\/dt><dd>9.*\$84\.86.*Active.*\$6\.00/);
  assert.match(render(bulldog), /10 years.*70%.*Desirability<\/dt><dd>6.*\$0\.00.*Expired.*\$7\.00/);
});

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

const base = "/src/features/CAP-07";
const { activeSellerBid, decisionFeedback } = await server.ssrLoadModule(`${base}/BidActions/bidDecisions.ts`);
const { default: feature } = await server.ssrLoadModule(`${base}/index.ts`);
const { OwnBidRows } = await server.ssrLoadModule(`${base}/BuyerBids/OwnBids.tsx`);
const { WorkspaceActionProvider } = await server.ssrLoadModule("/src/features/CAP-01/Workspace/contributions.tsx");
const { WorkspaceSessionContext } = await server.ssrLoadModule("/src/features/CAP-01/Workspace/session.ts");

const trader = { traderId: "trader-a", displayName: "Trader A" };
const session = { trader, signal: new AbortController().signal };
const bid = {
  bidId: "bid-b50", listingId: "listing-poodle", petId: "pet-poodle", amount: 50,
  buyerTraderId: "trader-b", buyerTraderName: "Trader B",
};
const trade = {
  bidId: bid.bidId, listingId: bid.listingId, petId: bid.petId, sellerTraderId: trader.traderId,
  buyerTraderId: bid.buyerTraderId, price: 50, mostRecentSecondaryMarketTradePrice: 50,
};
const accept = { action: "accept", bid, sellerTraderId: trader.traderId };
const render = (element) => renderToStaticMarkup(
  createElement(WorkspaceSessionContext.Provider, { value: session }, element),
);

test("the discovered seller contribution appears only on a listed holding and reports a missing binding", () => {
  const { Component } = feature.traderWorkspace.rowActions.find(action => action.resource === "traderPanel");
  const row = { resource: "traderPanel", petId: bid.petId };
  assert.equal(render(createElement(Component, { row })), "");
  const listed = render(createElement(Component, { row: { ...row, listingId: bid.listingId } }));
  assert.match(listed, /Seller bid actions unavailable/);
  assert.doesNotMatch(listed, /<button|Trade completed|Active bid from/);
});

test("only an active bid in My bids reaches the discovered withdrawal contribution", () => {
  const bids = [
    { ...bid, status: "active" },
    ...["withdrawn", "rejected", "outbid"].map(status => ({ ...bid, bidId: status, status })),
  ];
  const html = render(createElement(WorkspaceActionProvider, { actions: feature.traderWorkspace.rowActions },
    createElement(OwnBidRows, { bids })));
  assert.equal(html.match(/Bid withdrawal unavailable/g)?.length, 1);
  assert.doesNotMatch(html, /<button/);
});

test("seller read accepts the current listing bid and handles an empty or out-of-scope result", async () => {
  const read = response => activeSellerBid(response, bid.listingId, bid.petId, trader.traderId);
  assert.deepEqual(await read(Response.json({ ...bid, status: "active" })), { bid });
  assert.deepEqual(await read(new Response(null, { status: 204 })), { bid: null });
  assert.match((await read(Response.json({ ...bid, status: "active", listingId: "other" }))).error, /Could not load/);
  assert.match((await read(Response.json({ ...bid, status: "withdrawn" }))).error, /Could not load/);
  for (const [status, message] of [
    [401, "A valid Trader session is required."],
    [404, "The listing was not found."],
    [409, "This listing is no longer active."],
  ]) {
    assert.deepEqual(await read(new Response(null, { status })), { error: message });
  }
});

test("only matching operation responses confirm buyer withdrawal, seller rejection and settlement", async () => {
  const withdraw = { action: "withdraw", bidId: bid.bidId };
  const reject = { action: "reject", bidId: bid.bidId };
  assert.deepEqual(await decisionFeedback(Response.json({ ...bid, status: "withdrawn" }), withdraw),
    { kind: "success", close: true, message: "Bid withdrawn." });
  assert.equal((await decisionFeedback(Response.json({ ...bid, status: "active" }), withdraw)).kind, "error");
  assert.equal((await decisionFeedback(Response.json({ ...bid, bidId: "other", status: "withdrawn" }), withdraw)).kind, "error");
  assert.deepEqual(await decisionFeedback(new Response(null, { status: 204 }), reject),
    { kind: "success", close: true, message: "Bid rejected." });
  assert.deepEqual(await decisionFeedback(Response.json(trade), accept),
    { kind: "success", close: true, message: "Trade completed for $50.00." });
  for (const invalid of [{}, { ...trade, listingId: "other" }, { ...trade, price: 55 }]) {
    assert.equal((await decisionFeedback(Response.json(invalid), accept)).kind, "error");
  }
  assert.equal((await decisionFeedback(new Response(null, { status: 204 }), accept)).kind, "error");
});

test("out-of-scope, expired-session and stale decision responses retire the old action with an error", async () => {
  for (const [status, message] of [
    [401, "A valid Trader session is required."],
    [404, "The bid was not found."],
    [409, "This bid is no longer active."],
  ]) {
    const outcome = await decisionFeedback(Response.json({ message }, { status }), accept);
    assert.deepEqual(outcome, { kind: "error", close: true, message });
  }
});

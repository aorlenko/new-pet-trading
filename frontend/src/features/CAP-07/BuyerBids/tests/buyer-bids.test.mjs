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
const { batchFeedback, bidAmount, singleFeedback } = await server.ssrLoadModule(`${base}/BuyerBids/bids.ts`);
const { OwnBidRows } = await server.ssrLoadModule(`${base}/BuyerBids/OwnBids.tsx`);
const { WorkspaceActionProvider } = await server.ssrLoadModule("/src/features/CAP-01/Workspace/contributions.tsx");
const { WorkspaceSessionContext } = await server.ssrLoadModule("/src/features/CAP-01/Workspace/session.ts");
const { default: feature } = await server.ssrLoadModule(`${base}/index.ts`);

const session = {
  trader: { traderId: "trader-c", displayName: "Trader C" },
  signal: new AbortController().signal,
};
const row = { resource: "marketView", listingId: "listing-bulldog", petId: "pet-bulldog" };
const pug = { bidId: "bid-a", listingId: "listing-pug", petId: "pet-pug", amount: 0, status: "active" };
const bulldog = { bidId: "bid-b", listingId: row.listingId, petId: row.petId, amount: 52, status: "active" };

function renderInWorkspace(Component, props) {
  return renderToStaticMarkup(
    createElement(WorkspaceSessionContext.Provider, { value: session }, createElement(Component, props)),
  );
}

test("market action and buyer views register the live bidding bindings", () => {
  const { rowActions, views } = feature.traderWorkspace;
  const market = renderInWorkspace(rowActions.find(action => action.resource === "marketView").Component, { row });
  assert.match(market, /Place bid/);
  assert.match(market, /Add pet to bid batch/);
  assert.match(renderInWorkspace(views.find(view => view.resource === "marketView").Component),
    /Submit bid batch/);
  assert.equal(renderInWorkspace(views.find(view => view.resource === "ownBids").Component),
    "<p role=\"status\">Loading my bids…</p>");
});

test("amounts allow zero and decimals and reject empty, negative and non-finite values", () => {
  assert.deepEqual(["0", "50.5", ".25", "1e2"].map(bidAmount), [0, 50.5, 0.25, 100]);
  assert.deepEqual([null, "", "-1", "1e999", "0x12", "Infinity"].map(bidAmount), Array(6).fill(undefined));
});

test("single outcome distinguishes an active bid, an unlocked tie and a recorded lower bid", async () => {
  const input = { listingId: row.listingId, body: { amount: 52 } };
  assert.deepEqual(await singleFeedback(Response.json(bulldog, { status: 201 }), input),
    { kind: "success", message: "Bid is active." });
  const tie = await singleFeedback(Response.json({
    code: "equal_to_active_bid", message: "A $55 bid is already active. Enter a higher amount.",
  }, { status: 409 }), { ...input, body: { amount: 55 } });
  assert.equal(tie.kind, "error");
  assert.match(tie.message, /\$55\.00 bid is already active.*cash remains unlocked/);
  const lower = await singleFeedback(Response.json({
    ...bulldog, status: "rejected", reason: "below active bid",
  }, { status: 201 }), input);
  assert.equal(lower.kind, "error");
  assert.match(lower.message, /Rejected: below active bid/);
  assert.equal((await singleFeedback(new Response(null, { status: 404 }), input)).kind, "error");
});

test("batch refusal identifies the indexed listing and combined failure has no listing", async () => {
  const input = { bids: [
    { listingId: pug.listingId, amount: 0 },
    { listingId: bulldog.listingId, amount: 52 },
  ] };
  const lower = await batchFeedback(Response.json({
    bidIndex: 1, code: "below_active_bid", message: "The Bulldog bid is below its active bid.",
  }, { status: 409 }), input);
  assert.deepEqual(lower, {
    kind: "error", listingId: bulldog.listingId,
    message: "No bids were created. The Bulldog bid is below its active bid.",
  });
  const tie = await batchFeedback(Response.json({
    bidIndex: 1, code: "equal_to_active_bid", message: "A $52 bid is already active. Enter a higher amount.",
  }, { status: 409 }), input);
  assert.deepEqual(tie, {
    kind: "error", listingId: bulldog.listingId,
    message: "No bids were created. A $52.00 bid is already active. Enter a higher amount.",
  });
  const cash = await batchFeedback(Response.json({
    code: "insufficient_available_cash", message: "The combined amount exceeds your available cash.",
  }, { status: 422 }), input);
  assert.equal(cash.kind, "error");
  assert.equal(cash.listingId, undefined);
  assert.match(cash.message, /^No bids were created/);
  assert.equal((await batchFeedback(Response.json({ bids: [pug] }, { status: 201 }), input)).kind, "error");
  assert.equal((await batchFeedback(Response.json({ bids: [pug, bulldog] }, { status: 201 }), input)).kind,
    "success");
});

test("only active own bids expose a withdrawal row action", () => {
  const actions = [{
    resource: "ownBids", id: "withdraw", Component: ({ row }) => createElement("button", null, row.bidId),
  }];
  const bids = [pug, ...["rejected", "withdrawn", "outbid", "accepted"].map(status => ({
    ...bulldog, bidId: status, status, reason: status === "rejected" ? "below active bid" : undefined,
  }))];
  const html = renderToStaticMarkup(
    createElement(WorkspaceActionProvider, { actions }, createElement(OwnBidRows, { bids })),
  );
  assert.match(html, /Active.*Rejected \(below active bid\).*Withdrawn.*Outbid/);
  assert.doesNotMatch(html, /[Aa]ccepted/);
  assert.deepEqual(html.match(/<button>[^<]+<\/button>/g), ["<button>bid-a</button>"]);
});

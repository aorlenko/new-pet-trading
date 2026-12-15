// Run with Node 22.17 or newer and --experimental-strip-types.
import assert from "node:assert/strict";
import { afterEach, test } from "node:test";
import { RefreshSubscription } from "../subscription.ts";

class EventSourceStub extends EventTarget {
  static instances = [];
  closed = false;

  constructor(url) {
    super();
    assert.equal(url, "/api/v1/refresh");
    EventSourceStub.instances.push(this);
  }

  close() {
    this.closed = true;
  }

  refresh(resources) {
    this.dispatchEvent(new MessageEvent("refresh", { data: JSON.stringify({ resources }) }));
  }
}

globalThis.EventSource = EventSourceStub;
afterEach(() => {
  EventSourceStub.instances.length = 0;
});

function register(subscription, resources) {
  const reads = [];
  const results = [];
  const unregister = subscription.register({
    resources,
    read: signal => new Promise(resolve => reads.push({ signal, resolve })),
    update: result => results.push(result),
  });
  return { reads, results, unregister };
}

test("signals immediately refetch only matching queries and reconnect refetches all", () => {
  const subscription = new RefreshSubscription();
  const market = register(subscription, ["marketView", "petAnalysis"]);
  const bids = register(subscription, ["ownBids"]);
  assert.equal(EventSourceStub.instances.length, 0);
  assert.deepEqual([market.reads.length, bids.reads.length], [0, 0]);

  subscription.setTrader({ traderId: "trader-a" });
  const [source] = EventSourceStub.instances;
  source.dispatchEvent(new Event("open"));
  const before = [market.reads.length, bids.reads.length];

  source.dispatchEvent(new MessageEvent("refresh", { data: "invalid" }));
  source.refresh(["unknown"]);
  assert.deepEqual([market.reads.length, bids.reads.length], before);

  source.refresh(["marketView", "petAnalysis", "marketView"]);
  assert.deepEqual([market.reads.length, bids.reads.length], [before[0] + 1, before[1]]);
  source.dispatchEvent(new Event("open"));
  assert.deepEqual([market.reads.length, bids.reads.length], [before[0] + 2, before[1] + 1]);

  const pending = bids.reads.at(-1);
  bids.unregister();
  assert.equal(pending.signal.aborted, true);
  source.refresh(["ownBids"]);
  assert.equal(bids.reads.length, before[1] + 1);
});

test("a new account clears previous data, aborts reads and ignores old stream events", async () => {
  const subscription = new RefreshSubscription();
  subscription.setTrader({ traderId: "trader-a" });
  const panel = register(subscription, ["traderPanel"]);
  const [oldSource] = EventSourceStub.instances;
  panel.reads.at(-1).resolve("Trader A cached data");
  await Promise.resolve();
  assert.deepEqual(panel.results.at(-1), { status: "ready", data: "Trader A cached data" });
  oldSource.refresh(["traderPanel"]);
  const old = panel.reads.at(-1);

  subscription.setTrader(null);
  assert.equal(oldSource.closed, true);
  assert.equal(old.signal.aborted, true);
  assert.deepEqual(panel.results.at(-1), { status: "idle" });
  subscription.setTrader({ traderId: "trader-b" });
  const current = panel.reads.at(-1);
  const count = panel.reads.length;
  assert.equal(EventSourceStub.instances.length, 2);

  oldSource.refresh(["traderPanel"]);
  oldSource.dispatchEvent(new Event("open"));
  old.resolve("stale Trader A result");
  current.resolve("Trader B data");
  await Promise.resolve();
  assert.equal(panel.reads.length, count);
  assert.deepEqual(panel.results, [
    { status: "ready", data: "Trader A cached data" },
    { status: "idle" },
    { status: "ready", data: "Trader B data" },
  ]);
});

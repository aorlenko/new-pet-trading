import assert from "node:assert/strict";
import { after, test } from "node:test";
import { createElement } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { createServer } from "vite";

const vite = await createServer({ server: { middlewareMode: true }, appType: "custom" });
after(() => vite.close());

const { PetLifecycleMetrics, usePetLifecycle } = await vite.ssrLoadModule(
  "/src/features/CAP-03/index.ts",
);
const { WorkspaceSessionContext } = await vite.ssrLoadModule(
  "/src/features/CAP-01/Workspace/session.ts",
);

test("live contract example preserves fractional age and health", () => {
  const lifecycle = {
    petId: "labrador-3",
    breedId: "labrador",
    ageYears: 3.12,
    lifespanYears: 12,
    health: 92.11,
    desirability: 8,
    intrinsicValue: 54.53,
    expired: false,
  };
  const html = renderToStaticMarkup(createElement(PetLifecycleMetrics, { lifecycle }));
  assert.match(html, /<dt>Age<\/dt><dd>3\.12 years<\/dd>/);
  assert.match(html, /<dt>Health<\/dt><dd>92\.11%<\/dd>/);
  assert.match(html, /<dt>Desirability<\/dt><dd>8<\/dd>/);
  assert.match(html, /<dt>Intrinsic value<\/dt><dd>\$54\.53<\/dd>/);
  assert.match(html, /<dt>Lifecycle status<\/dt><dd>Active<\/dd>/);
});

test("a fresh snapshot at lifespan displays expiry and zero intrinsic value", () => {
  const lifecycle = {
    petId: "labrador-4",
    breedId: "labrador",
    ageYears: 11.99,
    lifespanYears: 12,
    health: 100,
    desirability: 8,
    intrinsicValue: 0.07,
    expired: false,
  };
  const before = renderToStaticMarkup(createElement(PetLifecycleMetrics, { lifecycle }));
  assert.match(before, /\$0\.07/);
  assert.match(before, /<dd>Active<\/dd>/);

  const expired = { ...lifecycle, ageYears: 12, intrinsicValue: 0, expired: true };
  const after = renderToStaticMarkup(createElement(PetLifecycleMetrics, { lifecycle: expired }));
  assert.match(after, /<dt>Age<\/dt><dd>12 years<\/dd>/);
  assert.match(after, /<dt>Intrinsic value<\/dt><dd>\$0\.00<\/dd>/);
  assert.match(after, /<dt>Lifecycle status<\/dt><dd>Expired<\/dd>/);
});

test("missing metrics report unavailable", () => {
  assert.equal(
    renderToStaticMarkup(createElement(PetLifecycleMetrics, { lifecycle: null })),
    "<p>Pet lifecycle unavailable.</p>",
  );
});

test("the discovered standalone binding waits for its first authenticated read", () => {
  function StandaloneLifecycle() {
    return createElement("p", null, usePetLifecycle("labrador-4").status);
  }
  const session = {
    trader: { traderId: "trader-a", displayName: "Trader A" },
    signal: new AbortController().signal,
  };
  const html = renderToStaticMarkup(createElement(
    WorkspaceSessionContext.Provider, { value: session }, createElement(StandaloneLifecycle),
  ));
  assert.equal(html, "<p>idle</p>");
});

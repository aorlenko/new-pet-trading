import assert from "node:assert/strict";
import { test } from "node:test";
import { preparePurchase, purchaseMessages } from "./purchase.ts";

const breeds = [
  { breedId: "labrador", breed: "Labrador", fixedRetailPrice: 100 },
  { breedId: "beagle", breed: "Beagle", fixedRetailPrice: 90 },
];
const supplies = [
  { breedId: "labrador", newSupplyCount: 3 },
  { breedId: "beagle", newSupplyCount: 0 },
];
const labrador = { breedId: "labrador", quantity: "1" };

test("two Labrador lines produce the contract batch and the combined price", () => {
  assert.deepEqual(preparePurchase([labrador, labrador], breeds, supplies), {
    request: { lines: [{ breed: "Labrador", quantity: 2 }] },
    totalRetailPrice: 200,
    shortfalls: [],
  });
});

test("stock validation uses the combined quantity and includes sold-out breeds", () => {
  const draft = [labrador, { ...labrador, quantity: "3" }, { breedId: "beagle", quantity: "1" }];
  const prepared = preparePurchase(draft, breeds, supplies);
  assert.equal(prepared.totalRetailPrice, 490);
  assert.deepEqual(prepared.shortfalls, [
    { breed: "Labrador", requestedQuantity: 4, newSupplyCount: 3 },
    { breed: "Beagle", requestedQuantity: 1, newSupplyCount: 0 },
  ]);
});

test("empty, unknown and non-positive or fractional lines cannot be submitted", () => {
  assert.equal(preparePurchase([], breeds, supplies), undefined);
  assert.equal(preparePurchase([{ ...labrador, breedId: "unknown" }], breeds, supplies), undefined);
  for (const quantity of ["", "0", "-1", "1.5", "Infinity"]) {
    assert.equal(preparePurchase([{ ...labrador, quantity }], breeds, supplies), undefined);
  }
});

test("the documented refusal bodies retain stock and cash details in the message", () => {
  const shortfalls = [{ breed: "Labrador", requestedQuantity: 2, newSupplyCount: 1 }];
  const cash = { availableCash: 199, totalRetailPrice: 200 };
  assert.match(purchaseMessages({ code: "invalid_request" })[0], /positive whole quantities/);
  assert.match(purchaseMessages({ code: "unauthorized" })[0], /Sign in again/);
  assert.deepEqual(purchaseMessages({ code: "insufficient_new_supply", shortfalls }), [
    "Insufficient new supply.", "Labrador: requested 2, 1 in stock.",
  ]);
  assert.deepEqual(purchaseMessages({ code: "insufficient_available_cash", ...cash }), [
    "Insufficient available cash.", "The purchase requires $200.00 and you have $199.00 available.",
  ]);
  assert.deepEqual(purchaseMessages({ code: "insufficient_new_supply_and_available_cash", shortfalls, ...cash }), [
    "Insufficient new supply and available cash.",
    "Labrador: requested 2, 1 in stock.",
    "The purchase requires $200.00 and you have $199.00 available.",
  ]);
});

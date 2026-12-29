import { writeFile } from "node:fs/promises";
import { expect, test } from "@playwright/test";
import { runBrowserCase } from "./run";

test("an unknown route offers a way back to the workspace", async ({ baseURL }, testInfo) => {
  await runBrowserCase("missing-page", baseURL!, testInfo);
});

test("Workspace shows only the selected dashboard or market", async ({ page }, testInfo) => {
  const fixtures: Record<string, object> = {
    "identity/session": { traderId: "trader-a", displayName: "Trader A" },
    "me/trader-panel": { inventory: [], availableCash: 100, lockedCash: 0, totalPortfolioValue: 100 },
    "me/notifications": { notifications: [] },
    leaderboard: { entries: [] },
    "pet-dictionary": { breeds: [] },
    "new-supply": { supplies: [] },
    "market/listings": { listings: [] },
    "me/bids": { bids: [] },
  };
  const requests = new Set<string>();
  await page.route("**/api/v1/**", route => {
    const key = new URL(route.request().url()).pathname.slice("/api/v1/".length);
    requests.add(key);
    return fixtures[key] ? route.fulfill({ json: fixtures[key] }) : route.fulfill({ status: 204 });
  });
  await page.goto("/");
  const menu = page.getByRole("navigation", { name: "Workspace sections" });
  const headings = page.locator("h3");
  const dashboard = ["Cash and owner inventory", "Notifications", "Leaderboard"];
  await expect(menu.getByRole("button")).toHaveText(["Dashboard", "Primary market", "Secondary market"]);
  await expect(menu.getByRole("button", { pressed: true })).toHaveText("Dashboard");
  await expect(headings).toHaveText(dashboard);
  await expect(page.getByText("Available cash")).toBeVisible();
  expect(requests.has("new-supply")).toBe(false);
  expect(requests.has("market/listings")).toBe(false);

  await menu.getByText("Primary market").click();
  await expect(headings).toHaveText(["Breed dictionary and buying"]);
  await expect(page.getByText("No supply counts to display.")).toBeVisible();
  await expect(page.getByText("Buy new pets")).toBeVisible();
  expect(requests.has("me/bids")).toBe(false);

  await menu.getByText("Secondary market").click();
  await expect(menu.getByRole("button", { pressed: true })).toHaveText("Secondary market");
  await expect(headings).toHaveText(["Market listings", "List my pets", "My bids"]);
  await expect(page.getByText("No active listings.")).toBeVisible();
  await expect(page.getByRole("form", { name: "Bid batch" })).toBeVisible();
  await expect(page.getByText("No bids.")).toBeVisible();
  const body = await page.screenshot({ animations: "disabled" });
  await testInfo.attach("secondary-market", { body, contentType: "image/png" });
  await writeFile(testInfo.outputPath("secondary-market.png"), body);

  await menu.getByText("Dashboard").click();
  await expect(headings).toHaveText(dashboard);
  await expect(page.getByText("No notifications yet.")).toBeVisible();
  await expect(page.getByRole("form", { name: "Bid batch" })).toHaveCount(0);
});

test("Traders manage their pets separately from bid targets", async ({ page }, testInfo) => {
  const lifecycle = {
    petId: "Poppy", breedId: "poodle", ageYears: 2, lifespanYears: 14,
    health: 98, desirability: 8, intrinsicValue: 75, expired: false,
  };
  const activeListing = { listingId: "mine", askingPrice: 90 };
  const fixtures: Record<string, object> = {
    "identity/session": { traderId: "trader-b", displayName: "Trader B" },
    "me/trader-panel": {
      availableCash: 100, lockedCash: 0, totalPortfolioValue: 250,
      inventory: [
        { lifecycle, marketValue: 75, activeListing },
        { lifecycle: { ...lifecycle, petId: "Pepper" }, marketValue: 75 },
      ],
    },
    "me/notifications": { notifications: [] },
    leaderboard: { entries: [] },
    "me/bids": { bids: [] },
    "market/listings": { listings: [
      { breedName: "Poodle", listing: { ...activeListing, sellerId: "trader-b", petId: "Poppy" } },
      { breedName: "Beagle", mostRecentTradePrice: null, newSupplyCount: 3,
        listing: { listingId: "other", sellerId: "trader-a", petId: "Sunny", askingPrice: 80 } },
    ] },
    "listings/other/analysis": { breedName: "Beagle", maintenanceCost: 5 },
    "listings/mine/active-bid": {
      status: "active", bidId: "offer", listingId: "mine", petId: "Poppy",
      buyerTraderId: "trader-a", buyerTraderName: "Trader A", amount: 85,
    },
  };
  await page.route("**/api/v1/**", route => {
    const key = new URL(route.request().url()).pathname.slice("/api/v1/".length);
    return fixtures[key] ? route.fulfill({ json: fixtures[key] }) : route.fulfill({ status: 204 });
  });
  await page.goto("/");
  const inventory = page.getByRole("list", { name: "Owned pets" });
  await expect(inventory).toContainText("Listed");
  await expect(inventory.getByRole("button")).toHaveCount(0);
  await page.getByRole("button", { name: "Secondary market" }).click();
  const offers = page.getByRole("list", { name: "Active listings" });
  await expect(offers.getByRole("button")).toHaveText(["Analyse Beagle"]);
  const seller = page.getByRole("region", { name: "List my pets" });
  for (const name of ["Withdraw listing", "Accept bid", "Reject bid", "List pet"]) {
    await expect(seller.getByRole("button", { name })).toBeEnabled();
  }
  await seller.getByRole("button", { name: "Withdraw listing" }).scrollIntoViewIfNeeded();
  await testInfo.attach("seller-controls", {
    body: await page.screenshot({ animations: "disabled" }), contentType: "image/png",
  });
  await offers.getByText("Analyse Beagle").click();
  await expect(page.getByRole("button", { name: "Place bid" })).toBeEnabled();
  await page.getByRole("button", { name: "Dashboard" }).click();
  await expect(inventory).toContainText("Pepper");
  await expect(inventory.getByRole("button")).toHaveCount(0);
});

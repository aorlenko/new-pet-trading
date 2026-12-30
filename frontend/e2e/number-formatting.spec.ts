import { expect, test } from "@playwright/test";

test("Workspace rounds displayed ages, desirability and prices across screens", async ({ page }, testInfo) => {
  const youngPet = {
    petId: "Poppy", breedId: "beagle", ageYears: 0.01, lifespanYears: 13,
    health: 98.25, desirability: 8.76, intrinsicValue: 75.126, expired: false,
  };
  const olderPet = { ...youngPet, petId: "Cedar", ageYears: 2.6, desirability: 7 };
  const amount = 81.236;
  const secondAmount = 64.567;
  const fixtures: Record<string, object> = {
    "identity/session": { traderId: "trader-a", displayName: "Trader A" },
    "me/trader-panel": {
      inventory: [
        { lifecycle: youngPet, marketValue: 76.006 },
        { lifecycle: olderPet, marketValue: 90, activeListing: { listingId: "mine", askingPrice: 90.126 } },
      ],
      availableCash: 100.126, lockedCash: 0, totalPortfolioValue: 266.132,
    },
    "me/notifications": { notifications: [{
      notificationId: "notice-1", kind: "bidReceived", pet: { petId: "Cedar", breed: "Beagle" },
      price: 20.129, counterparty: "Trader B", message: "Trader B bid $20.129 on your Beagle.",
    }] },
    leaderboard: { entries: [{ traderName: "Trader A", totalPortfolioValue: 266.132 }] },
    "pet-dictionary": { breeds: [{
      breedId: "beagle", breed: "Beagle", type: "Dog", lifespanYears: 13, startingDesirability: 7.24,
      startingHealthPercent: 100, startingAgeYears: 0, maintenanceCost: 4.236, fixedRetailPrice: 90,
    }] },
    "new-supply": { supplies: [{ breedId: "beagle", breed: "Beagle", newSupplyCount: 3 }] },
    "market/listings": { listings: [{
      breedId: "beagle", breedName: "Beagle", newSupplyCount: 3, mostRecentTradePrice: 70.235,
      listing: { listingId: "offer", petId: "Sunny", sellerId: "trader-b", askingPrice: 80.125 },
    }, {
      breedId: "pug", breedName: "Pug", newSupplyCount: 0, mostRecentTradePrice: null,
      listing: { listingId: "pug-offer", petId: "Sprout", sellerId: "trader-b", askingPrice: 63.456 },
    }] },
    "listings/offer/analysis": { breedName: "Beagle", maintenanceCost: 4.236 },
    "listings/pug-offer/analysis": { breedName: "Pug", maintenanceCost: 3 },
    "pets/Sunny/lifecycle": { ...youngPet, petId: "Sunny", ageYears: 1.4 },
    "pets/Sprout/lifecycle": { ...youngPet, petId: "Sprout", breedId: "pug", ageYears: 2 },
    "me/bids": { bids: [
      { bidId: "active-offer", listingId: "offer", petId: "Sunny", amount, status: "active" },
      { bidId: "old-offer", listingId: "previous", petId: "Sprout", amount: 5, status: "withdrawn" },
    ] },
  };
  await page.route("**/api/v1/**", route => {
    const request = route.request();
    const key = new URL(request.url()).pathname.slice("/api/v1/".length);
    if (key === "listings/offer/bids" && request.method() === "POST") {
      expect(request.postDataJSON()).toEqual({ amount });
      return route.fulfill({ status: 409, json: {
        code: "equal_to_active_bid", message: "A $81.236 bid is already active. Enter a higher amount.",
      } });
    }
    if (key === "bids/batch" && request.method() === "POST") {
      return route.fulfill({ status: 409, json: {
        bidIndex: 1, code: "equal_to_active_bid", message: "A $64.567 bid is already active. Enter a higher amount.",
      } });
    }
    return fixtures[key] ? route.fulfill({ json: fixtures[key] }) : route.fulfill({ status: 204 });
  });

  await page.goto("/");
  const inventory = page.getByRole("list", { name: "Owned pets" });
  const youngPetRow = inventory.getByRole("listitem").filter({ hasText: "Scout Larktide" });
  const olderPetRow = inventory.getByRole("listitem").filter({ hasText: "Bonnie Dawnlane" });
  await expect(youngPetRow.locator("dd")).toHaveText(["4 days", "98.25%", "8.8", "$75.13", "Active"]);
  await expect(youngPetRow).toContainText("Market value $76.01");
  await expect(olderPetRow.locator("dd")).toHaveText(["3 years", "98.25%", "7.0", "$75.13", "Active"]);
  await expect(olderPetRow).toContainText("Asking price $90.13");
  const notifications = page.getByRole("region", { name: "Notifications" });
  await expect(notifications).toContainText("Trader B bid $20.13 on your Beagle.");
  await expect(notifications.locator("dd")).toHaveText(["Bonnie Dawnlane (Beagle)", "$20.13", "Trader B"]);
  await expect(page.getByRole("region", { name: "Leaderboard" })).toContainText("$266.13");
  const body = await page.screenshot({
    animations: "disabled", fullPage: true, path: testInfo.outputPath("rounded-workspace-values.png"),
  });
  await testInfo.attach("rounded-workspace-values", { body, contentType: "image/png" });

  const menu = page.getByRole("navigation", { name: "Workspace sections" });
  await menu.getByRole("button", { name: "Primary market" }).click();
  const dictionary = page.getByRole("table", { name: "Pet dictionary", exact: true });
  await expect(dictionary.getByRole("columnheader", { name: "Initial age", exact: true })).toBeVisible();
  await expect(dictionary.getByRole("row", { name: /Beagle/ }).getByRole("cell"))
    .toHaveText(["Dog", "13", "7.2", "$4.24", "100%", "0 days", "$90.00"]);

  await menu.getByRole("button", { name: "Bids", exact: true }).click();
  const offers = page.getByRole("list", { name: "Active listings" });
  const beagleOffer = offers.getByRole("listitem").filter({ hasText: "Beagle" });
  await expect(beagleOffer.locator("dd")).toHaveText(["$80.13", "$70.24", "3"]);
  const ownBids = page.getByRole("list", { name: "My bid statuses" });
  await expect(ownBids.getByRole("listitem").filter({ hasText: "Twig Summerspring" })).toContainText("$81.24");
  await expect(ownBids.getByRole("listitem").filter({ hasText: "Basil Fernstep" })).toContainText("$5.00");
  await offers.getByRole("button", { name: "Analyse Twig Summerspring", exact: true }).click();
  const analysis = page.getByRole("region", { name: "Pet analysis for Twig Summerspring (Beagle)", exact: true });
  await expect(analysis.locator("dd")).toHaveText(["1 year", "98.25%", "8.8", "$75.13", "Active", "$4.24"]);
  const bid = analysis.getByRole("form", { name: "Single bid" });
  await bid.getByLabel("Bid amount (USD)").fill(String(amount));
  await bid.getByRole("button", { name: "Place bid" }).click();
  await expect(bid.getByRole("alert")).toContainText("A $81.24 bid is already active.");

  await analysis.getByRole("button", { name: "Add pet to bid batch" }).click();
  await offers.getByRole("button", { name: "Analyse Basil Fernstep", exact: true }).click();
  const pugAnalysis = page.getByRole("region", { name: "Pet analysis for Basil Fernstep (Pug)", exact: true });
  await pugAnalysis.getByRole("button", { name: "Add pet to bid batch" }).click();
  await pugAnalysis.getByRole("button", { name: "Close analysis" }).click();

  const batch = page.getByRole("form", { name: "Bid batch" });
  await batch.getByLabel("Bid for Twig Summerspring (USD)", { exact: true }).fill(String(amount));
  await batch.getByLabel("Bid for Basil Fernstep (USD)", { exact: true }).fill(String(secondAmount));
  const [batchRequest] = await Promise.all([
    page.waitForRequest(request =>
      request.method() === "POST" && new URL(request.url()).pathname === "/api/v1/bids/batch",
    ),
    batch.getByRole("button", { name: "Submit bid batch" }).click(),
  ]);
  expect(batchRequest.postDataJSON()).toEqual({ bids: [
    { listingId: "offer", amount },
    { listingId: "pug-offer", amount: secondAmount },
  ] });
  const batchAlert = batch.getByRole("alert");
  await expect(batchAlert).toHaveText(
    "Basil Fernstep. No bids were created. A $64.57 bid is already active. Enter a higher amount.",
  );
  await batchAlert.scrollIntoViewIfNeeded();
  await testInfo.attach("rounded-batch-bid-conflict", {
    body: await page.screenshot({
      animations: "disabled", path: testInfo.outputPath("rounded-batch-bid-conflict.png"),
    }),
    contentType: "image/png",
  });

  await menu.getByRole("button", { name: "My listings" }).click();
  const listed = page.getByRole("list", { name: "Actively listed pets" });
  await expect(listed).toContainText("Asking price $90.13");
  await expect(listed.locator("dd")).toHaveText(["3 years", "98.25%", "7.0", "$75.13", "Active"]);
  await expect(page.getByRole("list", { name: "Pets available to list" }).locator("dd"))
    .toHaveText(["4 days", "98.25%", "8.8", "$75.13", "Active"]);
});

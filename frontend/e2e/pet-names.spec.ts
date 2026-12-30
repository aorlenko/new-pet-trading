import { expect, test } from "@playwright/test";

test("Pet names follow the same pets across purchases, inventory and bids", async ({ page }, testInfo) => {
  const owned = { id: "5237cf0d26744a6ba9def390cb059452", name: "Frankie Everridge" };
  const first = { id: "ade4f9d991c348a3a595d45b6f507b35", name: "Louie Roseflower", listing: "listing-one" };
  const second = { id: "3df84d831d1b4688aa26a38d38d38d94", name: "Alfie Chestnutgrove", listing: "listing-two" };
  const historical = { id: "983a75f098764019ab0ad224fab2bbe5", name: "Pancake Roseflower", listing: "listing-closed" };
  const breed = {
    breedId: "beagle", breed: "Beagle", type: "Dog", lifespanYears: 13,
    startingDesirability: 7, maintenanceCost: 4, startingHealthPercent: 100,
    startingAgeYears: 0, fixedRetailPrice: 90,
  };
  const lifecycle = {
    petId: owned.id, breedId: breed.breedId, ageYears: 0, lifespanYears: breed.lifespanYears,
    health: 100, desirability: 7, intrinsicValue: 63, expired: false,
  };
  const stock = { breedId: breed.breedId, breed: breed.breed, newSupplyCount: 3 };
  let purchased = false;
  await page.route("**/api/v1/**", route => {
    const request = route.request();
    const key = new URL(request.url()).pathname.slice("/api/v1/".length);
    if (key === "new-pet-purchases") {
      expect(request.postDataJSON()).toEqual({ lines: [{ breed: "Beagle", quantity: 1 }] });
      purchased = true;
      return route.fulfill({ json: {
        totalRetailPrice: 90, availableCash: 210,
        pets: [{ ...lifecycle, breed: breed.breed, healthPercent: 100, mostRecentSecondaryMarketTradePrice: null }],
        supplies: [{ ...stock, newSupplyCount: 2 }],
      } });
    }
    if (key === "bids/batch") {
      expect(request.postDataJSON()).toEqual({ bids: [
        { listingId: first.listing, amount: 48 }, { listingId: second.listing, amount: 40 },
      ] });
      return route.fulfill({ status: 409, json: {
        code: "below_active_bid", message: "This bid is below its active bid.", bidIndex: 1,
      } });
    }
    const fixtures: Record<string, object> = {
      "identity/session": { traderId: "trader-a", displayName: "Trader A" },
      "pet-dictionary": { breeds: [breed] },
      "new-supply": { supplies: [stock] },
      "me/trader-panel": { inventory: purchased ? [{ lifecycle, marketValue: 63 }] : [],
        availableCash: purchased ? 210 : 300, lockedCash: 0, totalPortfolioValue: 300 },
      "me/notifications": { notifications: [{ notificationId: "notice-one", kind: "bidRejected",
        pet: { petId: historical.id, breed: breed.breed }, price: 44, counterparty: "Trader B",
        message: "Your bid for a Beagle was rejected." }] },
      leaderboard: { entries: [] },
      "market/listings": { listings: [first, second].map(pet => ({
        breedName: breed.breed, breedId: breed.breedId, mostRecentTradePrice: null, newSupplyCount: 2,
        listing: { listingId: pet.listing, petId: pet.id, sellerId: "trader-b", askingPrice: 80,
          listedAt: "2026-01-01T00:00:00Z" },
      })) },
      [`listings/${first.listing}/analysis`]: { breedName: breed.breed, maintenanceCost: 4 },
      [`listings/${second.listing}/analysis`]: { breedName: breed.breed, maintenanceCost: 4 },
      [`pets/${first.id}/lifecycle`]: { ...lifecycle, petId: first.id },
      [`pets/${second.id}/lifecycle`]: { ...lifecycle, petId: second.id },
      "me/bids": { bids: [
        { bidId: "active-bid", listingId: second.listing, petId: second.id, amount: 52, status: "active" },
        { bidId: "closed-bid", listingId: historical.listing, petId: historical.id, amount: 44, status: "rejected",
          reason: "listing withdrawn" },
      ] },
    };
    return fixtures[key] ? route.fulfill({ json: fixtures[key] }) : route.fulfill({ status: 204 });
  });

  await page.goto("/");
  await page.getByRole("button", { name: "Primary market" }).click();
  await page.getByRole("combobox", { name: "Breed 1" }).selectOption(breed.breedId);
  await page.getByRole("button", { name: "Purchase pets" }).click();
  const purchasedPets = page.getByRole("list", { name: "Purchased pets" });
  await expect(purchasedPets.getByRole("listitem")).toHaveText(`${owned.name} (Beagle)`);

  await page.reload();
  await expect(page.getByRole("list", { name: "Owned pets" }).getByRole("heading")).toHaveText(owned.name);
  const notices = page.getByRole("region", { name: "Notifications" });
  await expect(notices).toContainText(`${historical.name} (Beagle)`);
  await page.getByRole("button", { name: "My listings" }).click();
  await expect(page.getByRole("form", { name: `Manage listing for ${owned.name}` })).toBeVisible();
  await expect(page.getByRole("heading", { name: owned.name })).toBeVisible();

  await page.getByRole("button", { name: "Bids", exact: true }).click();
  const offers = page.getByRole("list", { name: "Active listings" });
  for (const pet of [first, second]) {
    await expect(offers.getByRole("listitem").filter({ hasText: pet.name })).toContainText("Beagle");
    await offers.getByRole("button", { name: `Analyse ${pet.name}` }).click();
    await expect(page.getByRole("heading", { name: `Pet analysis for ${pet.name}` })).toBeVisible();
    await page.getByRole("button", { name: "Add pet to bid batch" }).click();
  }
  const batch = page.getByRole("form", { name: "Bid batch" });
  await expect(batch.getByRole("button", { name: `Remove ${second.name} from batch` })).toBeVisible();
  await batch.getByRole("spinbutton", { name: `Bid for ${first.name} (USD)` }).fill("48");
  await batch.getByRole("spinbutton", { name: `Bid for ${second.name} (USD)` }).fill("40");
  await batch.getByRole("button", { name: "Submit bid batch" }).click();
  await expect(batch.getByRole("alert")).toHaveText(
    `${second.name}. No bids were created. This bid is below its active bid.`,
  );
  const bids = page.getByRole("list", { name: "My bid statuses" });
  const rows = bids.getByRole("listitem");
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0)).toContainText(`${second.name} · $52.00 · Active`);
  await expect(rows.nth(1)).toHaveText(`${historical.name} · $44.00 · Rejected (listing withdrawn)`);
  await expect(rows.nth(1).getByRole("button")).toHaveCount(0);
  for (const id of [owned.id, first.id, second.id, historical.id, first.listing, second.listing, historical.listing]) {
    await expect(page.getByText(id, { exact: false })).toHaveCount(0);
  }
  await bids.scrollIntoViewIfNeeded();
  await testInfo.attach("named-bid-targets", {
    body: await page.screenshot({ animations: "disabled", path: testInfo.outputPath("named-bid-targets.png") }),
    contentType: "image/png",
  });
});

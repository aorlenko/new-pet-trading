import { writeFile } from "node:fs/promises";
import { expect, test } from "@playwright/test";

test("an unknown route offers a way back to the workspace", async ({ page }, testInfo) => {
  test.setTimeout(25_000);
  await page.route("**/api/v1/identity/session", route => route.fulfill({ status: 401 }));
  await page.goto("/missing-test-route");

  await expect(page).toHaveURL("/missing-test-route");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("PetTrading Platform");
  const main = page.getByRole("main");
  await expect(main).toContainText("Page not found.");
  const back = main.getByRole("link", { name: "Back to workspace", exact: true });
  await expect(back).toBeVisible();
  await expect(back).toHaveAttribute("href", "/");
  await testInfo.attach("missing-page", {
    body: await page.screenshot({ animations: "disabled" }),
    contentType: "image/png",
  });

  await back.click();
  await expect(page).toHaveURL("/");
  await expect(main).toBeVisible();
  await expect(main).not.toContainText("Page not found.");
  await expect(main.getByRole("heading", { level: 2, name: "Trader A workspace" })).toBeVisible();
  await expect(main.getByRole("button", { name: "Sign in", exact: true })).toBeVisible();
});

test("Workspace shows only the selected screen", async ({ page }, testInfo) => {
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
  await expect(menu.getByRole("button")).toHaveText(["Dashboard", "Primary market", "Bids", "My listings"]);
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

  await menu.getByRole("button", { name: "Bids", exact: true }).click();
  await expect(menu.getByRole("button", { pressed: true })).toHaveText("Bids");
  await expect(headings).toHaveText(["Market listings", "My bids"]);
  await expect(page.getByText("No active listings.")).toBeVisible();
  await expect(page.getByRole("form", { name: "Bid batch" })).toBeVisible();
  await expect(page.getByText("No bids.")).toBeVisible();
  const body = await page.screenshot({ animations: "disabled" });
  await testInfo.attach("bids-workspace", { body, contentType: "image/png" });
  await writeFile(testInfo.outputPath("bids-workspace.png"), body);

  await menu.getByRole("button", { name: "My listings" }).click();
  await expect(menu.getByRole("button", { pressed: true })).toHaveText("My listings");
  await expect(headings).toHaveText(["My pets", "Listed pets"]);
  await expect(page.getByText("You do not own any pets yet.")).toBeVisible();
  await expect(page.getByText("You have no active listings.")).toBeVisible();
  await expect(page.getByRole("form", { name: "Bid batch" })).toHaveCount(0);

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
  let pepperListing: typeof activeListing | undefined;
  const fixtures: Record<string, object> = {
    "identity/session": { traderId: "trader-b", displayName: "Trader B" },
    "me/notifications": { notifications: [] },
    leaderboard: { entries: [] },
    "me/bids": { bids: [{ bidId: "my-offer", listingId: "other", petId: "Sunny", amount: 72, status: "active" }] },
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
  await page.addInitScript(() => {
    class FixtureEventSource extends EventTarget {
      private refresh = () => this.dispatchEvent(new MessageEvent("refresh", {
        data: JSON.stringify({ resources: ["traderPanel"] }),
      }));

      constructor() {
        super();
        window.addEventListener("fixture-listings-refresh", this.refresh);
      }

      close() {
        window.removeEventListener("fixture-listings-refresh", this.refresh);
      }
    }
    window.EventSource = FixtureEventSource as unknown as typeof EventSource;
  });
  await page.route("**/api/v1/**", route => {
    const request = route.request();
    const key = new URL(request.url()).pathname.slice("/api/v1/".length);
    if (key === "me/trader-panel") {
      return route.fulfill({ json: {
        availableCash: 100, lockedCash: 0, totalPortfolioValue: 250,
        inventory: [
          { lifecycle, marketValue: 75, activeListing },
          { lifecycle: { ...lifecycle, petId: "Pepper" }, marketValue: 75, activeListing: pepperListing },
        ],
      } });
    }
    if (key === "listings" && request.method() === "POST") {
      expect(request.postDataJSON()).toEqual({ petId: "Pepper", askingPrice: 82 });
      pepperListing = { listingId: "pepper-offer", askingPrice: 82 };
      return route.fulfill({ status: 201, json: pepperListing });
    }
    if (key === "listings/pepper-offer/withdraw" && request.method() === "POST") {
      pepperListing = undefined;
      return route.fulfill({ status: 200 });
    }
    return fixtures[key] ? route.fulfill({ json: fixtures[key] }) : route.fulfill({ status: 204 });
  });
  await page.goto("/");
  const inventory = page.getByRole("list", { name: "Owned pets" });
  await expect(inventory).toContainText("Listed");
  await expect(inventory.getByRole("button")).toHaveCount(0);
  await page.getByRole("button", { name: "Bids", exact: true }).click();
  const offers = page.getByRole("list", { name: "Active listings" });
  await expect(offers.getByRole("button")).toHaveText(["Analyse Twig Summerspring"]);
  const myBids = page.getByRole("region", { name: "My bids" });
  await expect(myBids).toContainText("Twig Summerspring · $72.00 · Active");
  await expect(myBids.getByRole("button", { name: "Withdraw bid" })).toBeEnabled();
  await expect(page.getByRole("form", { name: /Manage listing/ })).toHaveCount(0);
  await offers.getByRole("button", { name: "Analyse Twig Summerspring" }).click();
  await expect(page.getByRole("button", { name: "Place bid" })).toBeEnabled();

  await page.getByRole("button", { name: "My listings" }).click();
  const myPets = page.getByRole("region", { name: "My pets", exact: true });
  const listedPets = page.getByRole("region", { name: "Listed pets", exact: true });
  const pepperForm = myPets.getByRole("form", { name: "Manage listing for Pumpkin Snowbridge" });
  const listedPepper = listedPets.getByRole("listitem").filter({ hasText: "Pumpkin Snowbridge" });
  await expect(myPets.getByRole("listitem")).toHaveCount(1);
  await expect(listedPets.getByRole("listitem")).toHaveCount(1);
  await expect(listedPets).toContainText("Scout Larktide");
  await expect(pepperForm.getByRole("button", { name: "List pet" })).toBeEnabled();
  for (const name of ["Withdraw listing", "Accept bid", "Reject bid"]) {
    await expect(listedPets.getByRole("button", { name })).toBeEnabled();
  }
  await expect(offers).toHaveCount(0);
  await expect(myBids).toHaveCount(0);

  await pepperForm.getByLabel("Asking price (USD)").fill("82");
  await pepperForm.getByRole("button", { name: "List pet" }).click();
  await expect(pepperForm.getByRole("status")).toHaveText("Waiting for inventory to refresh.");
  await page.evaluate(() => window.dispatchEvent(new Event("fixture-listings-refresh")));
  await expect(myPets).toContainText("All your pets are listed.");
  await expect(pepperForm).toHaveCount(0);
  await expect(listedPepper).toContainText("Asking price $82.00");

  await listedPepper.getByRole("button", { name: "Withdraw listing" }).click();
  await expect(listedPepper.getByRole("status").filter({ hasText: "Waiting for inventory" })).toBeVisible();
  await page.evaluate(() => window.dispatchEvent(new Event("fixture-listings-refresh")));
  await expect(listedPepper).toHaveCount(0);
  await expect(pepperForm.getByRole("button", { name: "List pet" })).toBeEnabled();

  const preview = await page.screenshot({ animations: "disabled", fullPage: true });
  await testInfo.attach("my-listings-workspace", { body: preview, contentType: "image/png" });
  await writeFile(testInfo.outputPath("my-listings-workspace.png"), preview);

  await page.getByRole("button", { name: "Dashboard" }).click();
  await expect(inventory).toContainText("Pumpkin Snowbridge");
  await expect(inventory.getByRole("button")).toHaveCount(0);
});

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
  await expect(headings).toHaveText(["Market listings", "My bids"]);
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

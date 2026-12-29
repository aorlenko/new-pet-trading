import { expect, test } from "@playwright/test";

test("Sign out aligns with the app title at the upper right", async ({ page }, testInfo) => {
  const fixtures: Record<string, object> = {
    "identity/session": { traderId: "trader-a", displayName: "Trader A" },
    "me/trader-panel": { inventory: [], availableCash: 100, lockedCash: 0, totalPortfolioValue: 100 },
    "me/notifications": { notifications: [] },
    leaderboard: { entries: [] },
  };
  await page.route("**/api/v1/**", route => {
    const key = new URL(route.request().url()).pathname.slice("/api/v1/".length);
    if (key === "identity/session" && route.request().method() === "DELETE") {
      return route.fulfill({ status: 204 });
    }
    return fixtures[key] ? route.fulfill({ json: fixtures[key] }) : route.fulfill({ status: 204 });
  });

  await page.goto("/");
  const banner = page.getByRole("banner");
  const title = banner.getByRole("heading", { name: "PetTrading Platform" });
  const signOut = banner.getByRole("button", { name: "Sign out", exact: true });
  await expect(title).toBeVisible();
  await expect(signOut).toBeEnabled();
  await expect(page.getByRole("main").getByRole("button", { name: "Sign out", exact: true })).toHaveCount(0);

  const titleBox = (await title.boundingBox())!;
  const buttonBox = (await signOut.boundingBox())!;
  const contentRight = await banner.evaluate(header =>
    header.getBoundingClientRect().right - parseFloat(getComputedStyle(header).paddingRight),
  );
  expect(buttonBox.x).toBeGreaterThan(titleBox.x + titleBox.width);
  expect(Math.abs(buttonBox.x + buttonBox.width - contentRight)).toBeLessThan(1);
  expect(Math.abs(buttonBox.y + buttonBox.height / 2 - (titleBox.y + titleBox.height / 2))).toBeLessThan(1);

  await expect(page.getByText("Available cash")).toBeVisible();
  await expect(page.getByText("No notifications yet.")).toBeVisible();
  await testInfo.attach("header-sign-out", {
    body: await page.screenshot({ animations: "disabled", path: testInfo.outputPath("header-sign-out.png") }),
    contentType: "image/png",
  });

  const signOutRequest = page.waitForRequest(request =>
    request.method() === "DELETE" && new URL(request.url()).pathname === "/api/v1/identity/session",
  );
  await signOut.click();
  await signOutRequest;
  await expect(signOut).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Sign in" })).toBeEnabled();
  await expect(page.getByRole("navigation", { name: "Workspace sections" })).toHaveCount(0);
});

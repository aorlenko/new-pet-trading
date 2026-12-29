import { expect, test } from "@playwright/test";

test("Buy one pet and refresh the account without retrying a lost receipt", async ({ page }, testInfo) => {
  const breed = { breedId: "beagle", breed: "Beagle" };
  let orders = 0;
  let accountReads = 0;
  await page.route("**/api/v1/**", async route => {
    const request = route.request();
    const stock = { ...breed, newSupplyCount: 3 - orders };
    switch (new URL(request.url()).pathname.split("/").pop()) {
      case "session":
        return route.fulfill({ json: { traderId: "trader-a", displayName: "Trader A" } });
      case "pet-dictionary":
        return route.fulfill({ json: { breeds: [{ ...breed, type: "Dog", lifespanYears: 13,
          startingDesirability: 7, maintenanceCost: 4, startingHealthPercent: 100,
          startingAgeYears: 0, fixedRetailPrice: 90 }] } });
      case "new-supply":
        return route.fulfill({ json: { supplies: [stock] } });
      case "trader-panel":
        if (orders === 2) accountReads++;
        return route.fulfill({ json: { availableCash: 300 - orders * 90, lockedCash: 0,
          totalPortfolioValue: 300, inventory: Array.from({ length: orders }, (_, index) =>
            ({ lifecycle: { breedId: "beagle", petId: String(index) } })) } });
      case "new-pet-purchases":
        expect(request.method()).toBe("POST");
        expect(request.postDataJSON()).toEqual({ lines: [{ breed: "Beagle", quantity: 1 }] });
        orders++;
        if (orders !== 1) return route.fulfill({ status: 500, body: "" });
        return route.fulfill({ json: { totalRetailPrice: 90, availableCash: 210,
          pets: [{ breed: "Beagle", petId: "sample" }], supplies: [{ ...breed, newSupplyCount: 2 }] } });
      default:
        return route.fulfill({ status: 404 });
    }
  });
  await page.goto("/");
  await page.getByRole("button", { name: "Primary market" }).click();
  const select = page.getByRole("combobox", { name: "Breed 1" });
  async function buy() {
    await select.selectOption("beagle");
    await expect(page.getByLabel("Quantity 1")).toHaveValue("1");
    await page.getByRole("button", { name: "Purchase pets" }).click();
  }
  await buy();
  await expect(page.getByText("Purchased 1 pet for $90.00.")).toBeVisible();
  await buy();
  const alert = page.getByRole("alert");
  await expect(alert).toContainText("Receipt unavailable");
  await expect(alert).toContainText("Available cash now $120.00");
  await expect(alert).toContainText("Beagle owned now: 2");
  await expect(page.getByRole("table", { name: "New supply by breed" })).toContainText("1");
  await expect(page.getByLabel("Last successful purchase")).toHaveCount(0);
  await expect(select).toHaveValue("");
  await expect(page.getByRole("button", { name: "Purchase pets" })).toBeDisabled();
  expect(accountReads).toBeGreaterThan(0);
  expect(orders).toBe(2);
  await alert.scrollIntoViewIfNeeded();
  await testInfo.attach("purchase-account", {
    body: await page.screenshot({ animations: "disabled", path: testInfo.outputPath("purchase-account.png") }),
    contentType: "image/png",
  });
});

import { expect, test } from "@playwright/test";

test("an unknown route offers a way back to the workspace", async ({ page }, testInfo) => {
  await page.goto("/missing-test-route");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("PetTrading Platform");
  const main = page.getByRole("main");
  await expect(main).toContainText("Page not found.");
  const back = main.getByRole("link", { name: "Back to workspace" });
  await expect(back).toBeVisible();
  await testInfo.attach("missing-page", {
    body: await page.screenshot({ animations: "disabled" }),
    contentType: "image/png",
  });

  await back.click();
  await expect(page).toHaveURL("/");
  await expect(main).toBeVisible();
  await expect(main).not.toContainText("Page not found.");
});

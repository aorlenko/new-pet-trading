import { expect, test } from "@playwright/test";

test("Beta badge sits beside the platform title", async ({ page }, testInfo) => {
  await page.goto("/");
  const header = page.getByRole("banner");
  const title = header.getByRole("heading", { name: "PetTrading Platform", exact: true });
  const badge = header.getByText("Beta", { exact: true });
  await expect(title).toBeVisible();
  await expect(badge).toBeInViewport({ ratio: 1 });
  await expect(badge).not.toHaveCSS("background-color", "rgba(0, 0, 0, 0)");
  await expect(badge).not.toHaveCSS("border-top-left-radius", "0px");
  const heading = (await title.boundingBox())!;
  const label = (await badge.boundingBox())!;
  expect(label.x).toBeGreaterThan(heading.x + heading.width);
  expect(Math.abs(label.y + label.height / 2 - heading.y - heading.height / 2)).toBeLessThan(1);
  await testInfo.attach("beta-badge", {
    body: await page.screenshot({ animations: "disabled" }),
    contentType: "image/png",
  });
});

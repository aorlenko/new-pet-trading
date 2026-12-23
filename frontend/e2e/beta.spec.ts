import { test } from "@playwright/test";
import { runBrowserCase } from "./run";

test("Beta badge sits beside the platform title", async ({ baseURL }, testInfo) => {
  await runBrowserCase("beta-badge", baseURL!, testInfo);
});

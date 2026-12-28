import { test } from "@playwright/test";
import { runBrowserCase } from "./run";

test("an unknown route offers a way back to the workspace", async ({ baseURL }, testInfo) => {
  await runBrowserCase("missing-page", baseURL!, testInfo);
});

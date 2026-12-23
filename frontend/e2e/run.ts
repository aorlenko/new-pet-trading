import { execFile } from "node:child_process";
import { promisify } from "node:util";
import { readFile } from "node:fs/promises";
import { existsSync } from "node:fs";
import type { TestInfo } from "@playwright/test";

// Keep project selection, attachments and JSON reporting in the pipeline runner.
export async function runBrowserCase(name: string, url: string, info: TestInfo) {
  const { viewport, isMobile, hasTouch } = info.project.use;
  const image = info.outputPath(name + ".png");
  const trace = info.outputPath("trace.zip");
  const failure = info.outputPath("failure.png");
  try {
    await promisify(execFile)("dotnet", [
      "../tests/Browser/bin/Debug/net10.0/Browser.dll",
      name, url, String(viewport!.width), String(viewport!.height),
      String(!!isMobile), String(!!hasTouch), image, trace, failure,
    ], { timeout: 25000 });
    await info.attach(name, { body: await readFile(image), contentType: "image/png" });
  } catch (error) {
    if (existsSync(trace)) await info.attach("trace", { path: trace, contentType: "application/zip" });
    if (existsSync(failure)) await info.attach("screenshot", { path: failure, contentType: "image/png" });
    throw error;
  }
}

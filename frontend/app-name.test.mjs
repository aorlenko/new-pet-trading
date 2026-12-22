import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

test("the browser tab and app header both name Pet Trading Store", async () => {
  const read = (file) => readFile(new URL(file, import.meta.url), "utf8");
  assert.match(await read("index.html"), /<title>Pet Trading Store<\/title>/);
  assert.match(await read("src/App.tsx"), /<h1>Pet Trading Store<\/h1>/);
});

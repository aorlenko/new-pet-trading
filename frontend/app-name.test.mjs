import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

test("the browser tab and app header both name PetTrading Platform", async () => {
  const read = (file) => readFile(new URL(file, import.meta.url), "utf8");
  assert.match(await read("index.html"), /<title>PetTrading Platform<\/title>/);
  assert.match(await read("src/App.tsx"), /<h1>PetTrading Platform<\/h1>/);
});

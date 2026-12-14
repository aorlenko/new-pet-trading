const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } = require("node:fs");
const { tmpdir } = require("node:os");
const { join } = require("node:path");
const { before, test } = require("node:test");

const project = join(__dirname, "TradingPets.Contracts.csproj");

before(() => {
    const build = spawnSync("dotnet", ["build", project], { encoding: "utf8" });
    assert.ifError(build.error);
    assert.equal(build.status, 0, build.stdout + build.stderr);
});

function compose(t, fragment) {
    const directory = mkdtempSync(join(tmpdir(), "trading-pets-contract-"));
    t.after(() => rmSync(directory, { recursive: true, force: true }));
    const capabilities = join(directory, "contracts", "v1", "capabilities");
    mkdirSync(capabilities, { recursive: true });
    const template = readFileSync(join(__dirname, "../v1/openapi.yaml"));
    writeFileSync(join(capabilities, "../openapi.yaml"), template);
    writeFileSync(join(capabilities, "CAP-99.yaml"), fragment);

    const result = spawnSync("dotnet", ["run", "--no-build", "--project", project], {
        cwd: directory,
        encoding: "utf8",
    });
    assert.ifError(result.error);
    const output = result.status === 0
        ? readFileSync(join(directory, "contracts/tools/obj/composed/openapi.yaml"), "utf8")
        : "";
    return { ...result, output };
}

test("resolves workspace references under keys also used by OpenAPI objects", (t) => {
    const result = compose(t, `
components:
  examples:
    Refresh:
      value:
        $ref: '#/literal-example-data'
x-workspace:
  example:
    value:
      $ref: '#/components/examples/Refresh'
`);
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.output, /\$ref: '#\/components\/examples\/Refresh'/);
    assert.match(result.output, /\$ref: '#\/literal-example-data'/);
});

test("rejects a dangling workspace reference under an example key", (t) => {
    const result = compose(t, `
x-workspace:
  example:
    $ref: '#/components/examples/Missing'
`);
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/x-workspace\/example\/\$ref: unresolved reference/);
});

const linkFragment = (operation) => `
paths:
  /example:
    post:
      requestBody:
        content:
          application/json:
            schema:
              $ref: '#/components/schemas/Payload'
      responses:
        '200':
          description: OK
          links:
            inline:
              operationRef: '#/paths/~1example/post'
              parameters:
                options:
                  - $ref: '#/literal-link-parameter'
            named:
              $ref: '#/components/links/Follow'
components:
  schemas:
    Payload:
      type: object
  links:
    Follow:
      operationRef: '${operation}'
      requestBody:
        $ref: '#/literal-link-body'
`;

test("preserves literal Link inputs alongside resolvable OpenAPI references", (t) => {
    const result = compose(t, linkFragment("#/paths/~1example/post"));
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.output, /\$ref: '#\/literal-link-parameter'/);
    assert.match(result.output, /\$ref: '#\/literal-link-body'/);
    assert.match(result.output, /\$ref: '#\/components\/schemas\/Payload'/);
});

test("still rejects a dangling Link operationRef", (t) => {
    const result = compose(t, linkFragment("#/paths/~1missing/post"));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/components\/links\/Follow\/operationRef: unresolved reference/);
});

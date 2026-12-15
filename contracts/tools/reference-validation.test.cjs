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

test("rejects a Link operationRef that points to a schema", (t) => {
    const result = compose(t, linkFragment("#/components/schemas/Payload"));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/components\/links\/Follow\/operationRef: unresolved reference/);
});

const operationIdFragment = (target, secondOperation = "") => `
paths:
  /example:
    get:
      operationId: readExample
      responses:
        '200':
          description: OK
${secondOperation}
components:
  links:
    Follow:
      operationId: ${target}
`;

test("resolves a Link operationId to an operation", (t) => {
    const result = compose(t, operationIdFragment("readExample"));
    assert.equal(result.status, 0, result.stderr);
});

test("rejects a missing Link operationId", (t) => {
    const result = compose(t, operationIdFragment("missing"));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/components\/links\/Follow\/operationId: unresolved operation ID/);
});

test("rejects an ambiguous Link operationId", (t) => {
    const result = compose(t, operationIdFragment("readExample", `
  /second:
    get:
      operationId: readExample
      responses:
        '200':
          description: OK
`));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/components\/links\/Follow\/operationId: ambiguous operation ID/);
});

test("indexes operations in reusable path items and callbacks", (t) => {
    const result = compose(t, `
components:
  pathItems:
    Example:
      post:
        responses:
          '200':
            description: OK
        callbacks:
          updated:
            '{$request.body#/url}':
              post:
                operationId: update
                responses:
                  '200':
                    description: OK
  links:
    ByPointer:
      operationRef: '#/components/pathItems/Example/post/callbacks/updated/%7B$request.body%23~1url%7D/post'
    ById:
      operationId: update
`);
    assert.equal(result.status, 0, result.stderr);
});

test("resolves relative references to the assembled OpenAPI document", (t) => {
    const result = compose(t, `
paths:
  /example:
    get:
      responses:
        '200':
          description: OK
components:
  pathItems:
    Example:
      $ref: './openapi.yaml#/paths/~1example'
  links:
    Follow:
      operationRef: 'openapi.yaml#/paths/~1example/get'
`);
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.output, /operationRef: ['"]?openapi\.yaml#\/paths\/~1example\/get/);
});

test("rejects operation references to other documents", (t) => {
    const result = compose(t, linkFragment("other.yaml#/paths/~1example/post"));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/components\/links\/Follow\/operationRef: unresolved reference/);
});

const discriminatorFragment = (uri) => `
components:
  schemas:
    Pet:
      oneOf:
        - $ref: '#/components/schemas/Dog'
      discriminator:
        propertyName: kind
        mapping:
          byName: Dog
          byPointer: '#/components/schemas/Dog'
          byUri: '${uri}'
    Dog:
      $id: 'https://schemas.example.org/dog'
      type: object
`;

test("resolves discriminator mappings to registered schema resources", (t) => {
    const result = compose(t, discriminatorFragment("https://schemas.example.org/dog"));
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.output, /byUri: ['"]?https:\/\/schemas\.example\.org\/dog/);
});

test("rejects discriminator mappings to unregistered schema resources", (t) => {
    const result = compose(t, discriminatorFragment("https://schemas.example.org/missing"));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /discriminator\/mapping\/byUri: unresolved discriminator target/);
});

test("preserves scalar Paths Object extensions alongside path items", (t) => {
    const result = compose(t, `
paths:
  x-route-version: '2026-12'
  /example:
    get:
      responses:
        '200':
          description: OK
`);
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.output, /x-route-version: ['"]?2026-12['"]?\r?\n/);
    assert.match(result.output, /\/example:\r?\n/);
});

test("preserves opaque extension values and validates similarly named components", (t) => {
    const result = compose(t, `
x-metadata:
  $ref: '#/opaque-root'
paths:
  x-path-data:
    - $ref: '#/opaque-path'
  /example:
    get:
      x-operation-data:
        operationRef: '#/opaque-operation'
      responses:
        x-response-data:
          $ref: '#/opaque-response'
        '200':
          description: OK
components:
  x-revision: 3
  x-data:
    $ref: '#/opaque-component'
  schemas:
    x-schema:
      $ref: '#/components/schemas/Payload'
    Payload:
      type: string
`);
    assert.equal(result.status, 0, result.stderr);
    for (const value of ["root", "path", "operation", "response", "component"]) {
        assert.ok(result.output.includes(`#/opaque-${value}`), result.output);
    }
    assert.match(result.output, /x-revision: 3/);
});

test("rejects unresolved refs in components with x-prefixed names", (t) => {
    const result = compose(t, `
components:
  schemas:
    x-schema:
      $ref: '#/components/schemas/Missing'
`);
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /#\/components\/schemas\/x-schema\/\$ref: unresolved reference/);
});

test("rejects a schema reference to an OpenAPI scalar", (t) => {
    const result = compose(t, `
components:
  schemas:
    Payload:
      $ref: '#/info/title'
`);
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /Payload\/\$ref: unresolved reference '#\/info\/title'/);
});

test("rejects a schema resource pointer to an example mapping", (t) => {
    const result = compose(t, `
components:
  schemas:
    Payload:
      $id: 'https://schemas.example.org/payload'
      examples:
        - type: string
      $dynamicRef: '#/examples/0'
`);
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /Payload\/\$dynamicRef: unresolved reference '#\/examples\/0'/);
});

test("resolves pointers to inline and boolean schemas", (t) => {
    const result = compose(t, `
paths:
  /example:
    get:
      parameters:
        - name: filter
          in: query
          schema:
            allOf:
              - true
              - type: string
      responses:
        '200':
          description: OK
components:
  schemas:
    Payload:
      $ref: '#/paths/~1example/get/parameters/0/schema/allOf/0'
`);
    assert.equal(result.status, 0, result.stderr);
});

test("rejects a discriminator mapping to an OpenAPI scalar", (t) => {
    const result = compose(t, discriminatorFragment("#/info/title"));
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /discriminator\/mapping\/byUri: unresolved discriminator target/);
});

test("rejects a Response reference to a Schema Object", (t) => {
    const result = compose(t, `
paths:
  /example:
    get:
      responses:
        '200':
          $ref: '#/components/schemas/Payload'
components:
  schemas:
    Payload:
      type: string
`);
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /responses\/200\/\$ref: unresolved reference/);
});

test("resolves reusable and inline Response references", (t) => {
    const result = compose(t, `
paths:
  /example:
    get:
      responses:
        '200':
          description: OK
        '201':
          $ref: '#/components/responses/Success'
components:
  responses:
    Success:
      $ref: '#/paths/~1example/get/responses/200'
`);
    assert.equal(result.status, 0, result.stderr);
});

test("rejects a recursive YAML alias even inside opaque extension data", (t) => {
    const result = compose(t, `
x-metadata: &outer
  child:
    - *outer
`);
    assert.equal(result.status, 1, result.stdout + result.stderr);
    assert.match(result.stderr, /CAP-99\.yaml:.*Recursive YAML alias '\*outer'/);
});

test("preserves shared nonrecursive YAML aliases", (t) => {
    const result = compose(t, `
components:
  schemas:
    Payload: &payload
      type: string
    Alias: *payload
    Consumer:
      $ref: '#/components/schemas/Alias'
`);
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.output, /Payload: &a\d+/);
    assert.match(result.output, /Alias: \*a\d+/);
});

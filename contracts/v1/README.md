# Trading Pets OpenAPI v1

From the repository root, run:

```sh
dotnet run --project contracts/tools/TradingPets.Contracts.csproj
```

Open `contracts/tools/obj/composed/openapi.yaml` after a successful run. This generated file is ignored by Git. A composition error exits nonzero and leaves any previous successful output in place.

## Fragment format

Keep document-level OpenAPI metadata in `openapi.yaml`. The composer reads the template, then direct `.yaml` files in `shared/`, then `capabilities/CAP-xx.yaml`. It processes filenames in ordinal order within each directory and preserves entry order from each file. Adding a fragment requires no edit to the template.

- Use one `capabilities/CAP-xx.yaml` file per capability. Place common operations and reusable definitions in their owning fragment under `shared/`.
- Put operations under `paths`, grouped by path and HTTP method. Two fragments may add different methods to the same path. Define each path-level field once. A scalar extension such as `paths.x-route-version` is preserved as written and may be defined only once.
- Put schemas, responses, security schemes and other reusable objects in the corresponding `components` category. Keep scenario and SSE refresh payloads with their owners as inline examples or named `components.examples`. Use the shared refresh envelope and canonical resource selectors when that contract is available.
- Use top-level `x-*` extensions for contract metadata. For a reference-only capability, put references to owning operations and examples under `x-workspace`. Use distinct mapping keys for each contributor. The composer preserves extension values and merges the first level of mapping extensions.
- Use local JSON Pointer references against the assembled document, such as `$ref: '#/components/schemas/Example'`. Escape a slash as `~1` and a tilde as `~0` within each pointer token. References work across fragments regardless of discovery order. Keep inline sample payloads under `example` or the `value` of a named Example Object.

References inside `x-workspace` metadata are checked at any depth. Other OpenAPI extensions retain their literal values. A Link's `operationRef` must point to an operation in the assembled document, for example `openapi.yaml#/paths/~1example/get`. A Link's `operationId` must identify a unique operation. Link parameters and request bodies are preserved as literal values or runtime expressions.

Schema `$ref` and `$dynamicRef` resolve against their enclosing `$id` resource, or the assembled document when no `$id` applies. They can point to a resource, a JSON Pointer within it, or a `$anchor` or `$dynamicAnchor` declared in it. Relative resource identifiers resolve against the enclosing resource URI, with `https://openapi.invalid/openapi.yaml` as the composition base. All targets must be present in the assembled document.

Discriminator mappings can target a component schema name, a document pointer, or a schema URI registered by `$id`.

YAML anchors and aliases are scoped to their input file. The composer assigns unique anchor names in the output to preserve alias targets from each file.

The composer rejects duplicate mapping keys in source YAML, duplicate merged entries and references it cannot resolve within the assembled document.

## Frontend development from the contract

Compose the YAML and find the operation under `paths`. Follow its parameter, request-body and response schema references. Use the declared required fields, nullability, enums and status codes to write the TypeScript request and response types. Inspect the media type examples and named examples to understand payload shapes and review expected UI states. Use refresh examples to identify the affected reads, which the app will refetch over HTTP on a signal or reconnect.

Keep calls pointed at the real API and implement loading, error and unavailable states while it is under development. The examples are documentation for inspection and manual review. Keep them out of the application runtime.

## Manual composition checks

Run `node --test contracts/tools/reference-validation.test.cjs` from the repository root to check reference validation and literal payload preservation.

Start with the unmodified template and run the composer. Create a temporary `capabilities/CAP-99.yaml` with the following content:

```yaml
paths:
  /example:
    get:
      responses:
        '200':
          description: Manual composition check
          content:
            application/json:
              schema:
                $ref: '#/components/schemas/Example'
components:
  schemas:
    Example:
      type: string
  examples:
    ExampleRefresh:
      value:
        resources: [leaderboard]
x-workspace:
  examples:
    - $ref: '#/components/examples/ExampleRefresh'
  operations:
    - $ref: '#/paths/~1example/get'
```

1. Compose twice and confirm identical output containing the operation, schema, example and workspace references.
2. Copy the fragment to a second unused capability filename and confirm a duplicate operation error. Remove `paths` from the copy and confirm a duplicate component error, then remove the copy.
3. Change the schema reference in the first fragment to a missing name and confirm composition fails. Restore it, then repeat with a missing workspace operation to verify references in extension metadata.
4. Remove the temporary fragment and compose again. Confirm the temporary operation and example are absent.

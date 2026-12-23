using System.Diagnostics;
using Xunit;

public class References
{
    private static (int Status, string Output, string Error) Compose(string fragment)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var v1 = root.CreateSubdirectory("contracts/v1");
            File.Copy(Path.Join(AppContext.BaseDirectory, "openapi.yaml"), Path.Join(v1.FullName, "openapi.yaml"));
            File.WriteAllText(Path.Join(v1.CreateSubdirectory("capabilities").FullName, "CAP-99.yaml"), fragment);
            using var tool = Process.Start(new ProcessStartInfo("dotnet")
            {
                ArgumentList = { Path.Join(AppContext.BaseDirectory, "TradingPets.Contracts.dll") },
                WorkingDirectory = root.FullName,
                RedirectStandardError = true
            })!;
            var error = tool.StandardError.ReadToEnd();
            tool.WaitForExit();
            var output = tool.ExitCode == 0
                ? File.ReadAllText(Path.Join(root.FullName, "contracts/tools/obj/composed/openapi.yaml"))
                : "";
            return (tool.ExitCode, output, error);
        }
        finally { root.Delete(true); }
    }

    private static string linkFragment(string operation) => $$"""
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
      operationRef: '{{operation}}'
      requestBody:
        $ref: '#/literal-link-body'

""";

    private static string operationIdFragment(string target, string secondOperation = "") => $$"""
paths:
  /example:
    get:
      operationId: readExample
      responses:
        '200':
          description: OK
{{secondOperation}}
components:
  links:
    Follow:
      operationId: {{target}}

""";

    private static string discriminatorFragment(string uri) => $$"""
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
          byUri: '{{uri}}'
    Dog:
      $id: 'https://schemas.example.org/dog'
      type: object

""";

    [Fact]
    public void ResolvesWorkspaceReferencesUnderKeysAlsoUsedByOpenAPIObjects()
    {
        var result = Compose("""
components:
  examples:
    Refresh:
      value:
        $ref: '#/literal-example-data'
x-workspace:
  example:
    value:
      $ref: '#/components/examples/Refresh'

""");
        Assert.True(result.Status == 0, result.Error);
        Assert.Matches(@"\$ref: '#/components/examples/Refresh'", result.Output);
        Assert.Matches(@"\$ref: '#/literal-example-data'", result.Output);
    }

    [Fact]
    public void RejectsADanglingWorkspaceReferenceUnderAnExampleKey()
    {
        var result = Compose("""
x-workspace:
  example:
    $ref: '#/components/examples/Missing'

""");
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/x-workspace/example/\$ref: unresolved reference", result.Error);
    }

    [Fact]
    public void PreservesLiteralLinkInputsAlongsideResolvableOpenAPIReferences()
    {
        var result = Compose(linkFragment("#/paths/~1example/post"));
        Assert.True(result.Status == 0, result.Error);
        Assert.Matches(@"\$ref: '#/literal-link-parameter'", result.Output);
        Assert.Matches(@"\$ref: '#/literal-link-body'", result.Output);
        Assert.Matches(@"\$ref: '#/components/schemas/Payload'", result.Output);
    }

    [Fact]
    public void StillRejectsADanglingLinkOperationRef()
    {
        var result = Compose(linkFragment("#/paths/~1missing/post"));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/components/links/Follow/operationRef: unresolved reference", result.Error);
    }

    [Fact]
    public void RejectsALinkOperationRefThatPointsToASchema()
    {
        var result = Compose(linkFragment("#/components/schemas/Payload"));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/components/links/Follow/operationRef: unresolved reference", result.Error);
    }

    [Fact]
    public void ResolvesALinkOperationIdToAnOperation()
    {
        var result = Compose(operationIdFragment("readExample"));
        Assert.True(result.Status == 0, result.Error);
    }

    [Fact]
    public void RejectsAMissingLinkOperationId()
    {
        var result = Compose(operationIdFragment("missing"));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/components/links/Follow/operationId: unresolved operation ID", result.Error);
    }

    [Fact]
    public void RejectsAnAmbiguousLinkOperationId()
    {
        var result = Compose(operationIdFragment("readExample", """
  /second:
    get:
      operationId: readExample
      responses:
        '200':
          description: OK

"""));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/components/links/Follow/operationId: ambiguous operation ID", result.Error);
    }

    [Fact]
    public void IndexesOperationsInReusablePathItemsAndCallbacks()
    {
        var result = Compose("""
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

""");
        Assert.True(result.Status == 0, result.Error);
    }

    [Fact]
    public void ResolvesRelativeReferencesToTheAssembledOpenAPIDocument()
    {
        var result = Compose("""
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

""");
        Assert.True(result.Status == 0, result.Error);
        Assert.Matches(@"operationRef: ['""]?openapi\.yaml#/paths/~1example/get", result.Output);
    }

    [Fact]
    public void RejectsOperationReferencesToOtherDocuments()
    {
        var result = Compose(linkFragment("other.yaml#/paths/~1example/post"));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/components/links/Follow/operationRef: unresolved reference", result.Error);
    }

    [Fact]
    public void ResolvesDiscriminatorMappingsToRegisteredSchemaResources()
    {
        var result = Compose(discriminatorFragment("https://schemas.example.org/dog"));
        Assert.True(result.Status == 0, result.Error);
        Assert.Matches(@"byUri: ['""]?https://schemas\.example\.org/dog", result.Output);
    }

    [Fact]
    public void RejectsDiscriminatorMappingsToUnregisteredSchemaResources()
    {
        var result = Compose(discriminatorFragment("https://schemas.example.org/missing"));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"discriminator/mapping/byUri: unresolved discriminator target", result.Error);
    }

    [Fact]
    public void PreservesScalarPathsObjectExtensionsAlongsidePathItems()
    {
        var result = Compose("""
paths:
  x-route-version: '2026-12'
  /example:
    get:
      responses:
        '200':
          description: OK

""");
        Assert.True(result.Status == 0, result.Error);
        Assert.Matches(@"x-route-version: ['""]?2026-12['""]?\r?\n", result.Output);
        Assert.Matches(@"/example:\r?\n", result.Output);
    }

    [Fact]
    public void PreservesOpaqueExtensionValuesAndValidatesSimilarlyNamedComponents()
    {
        var result = Compose("""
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

""");
        Assert.True(result.Status == 0, result.Error);
        foreach (var key in new[] { "root", "path", "operation", "response", "component" })
            Assert.Contains("#/opaque-" + key, result.Output);
        Assert.Matches(@"x-revision: 3", result.Output);
    }

    [Fact]
    public void RejectsUnresolvedRefsInComponentsWithXPrefixedNames()
    {
        var result = Compose("""
components:
  schemas:
    x-schema:
      $ref: '#/components/schemas/Missing'

""");
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"#/components/schemas/x-schema/\$ref: unresolved reference", result.Error);
    }

    [Fact]
    public void RejectsASchemaReferenceToAnOpenAPIScalar()
    {
        var result = Compose("""
components:
  schemas:
    Payload:
      $ref: '#/info/title'

""");
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"Payload/\$ref: unresolved reference '#/info/title'", result.Error);
    }

    [Fact]
    public void RejectsASchemaResourcePointerToAnExampleMapping()
    {
        var result = Compose("""
components:
  schemas:
    Payload:
      $id: 'https://schemas.example.org/payload'
      examples:
        - type: string
      $dynamicRef: '#/examples/0'

""");
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"Payload/\$dynamicRef: unresolved reference '#/examples/0'", result.Error);
    }

    [Fact]
    public void ResolvesPointersToInlineAndBooleanSchemas()
    {
        var result = Compose("""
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

""");
        Assert.True(result.Status == 0, result.Error);
    }

    [Fact]
    public void RejectsADiscriminatorMappingToAnOpenAPIScalar()
    {
        var result = Compose(discriminatorFragment("#/info/title"));
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"discriminator/mapping/byUri: unresolved discriminator target", result.Error);
    }

    [Fact]
    public void RejectsAResponseReferenceToASchemaObject()
    {
        var result = Compose("""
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

""");
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"responses/200/\$ref: unresolved reference", result.Error);
    }

    [Fact]
    public void ResolvesReusableAndInlineResponseReferences()
    {
        var result = Compose("""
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

""");
        Assert.True(result.Status == 0, result.Error);
    }

    [Fact]
    public void RejectsARecursiveYAMLAliasEvenInsideOpaqueExtensionData()
    {
        var result = Compose("""
x-metadata: &outer
  child:
    - *outer

""");
        Assert.True(result.Status == 1, result.Error);
        Assert.Matches(@"CAP-99\.yaml:.*Recursive YAML alias '\*outer'", result.Error);
    }

    [Fact]
    public void PreservesSharedNonrecursiveYAMLAliases()
    {
        var result = Compose("""
components:
  schemas:
    Payload: &payload
      type: string
    Alias: *payload
    Consumer:
      $ref: '#/components/schemas/Alias'

""");
        Assert.True(result.Status == 0, result.Error);
        Assert.Matches(@"Payload: &a\d+", result.Output);
        Assert.Matches(@"Alias: \*a\d+", result.Output);
    }
}

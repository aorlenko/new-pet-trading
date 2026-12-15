using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

internal static class ContractComposer
{
    private static readonly TagName[] StringKeyTags =
        [TagName.Empty, new("tag:yaml.org,2002:str"), new("!")];

    private static readonly HashSet<string> HttpMethods =
        ["get", "put", "post", "delete", "options", "head", "patch", "trace"];

    private static readonly HashSet<string> NamedSubschemas =
        ["properties", "patternProperties", "$defs", "definitions", "dependentSchemas"];

    private static readonly HashSet<string> SubschemaFields =
    [
        "additionalProperties", "unevaluatedProperties", "propertyNames",
        "items", "contains", "unevaluatedItems", "not", "if", "then", "else", "contentSchema"
    ];

    private static readonly HashSet<string> SubschemaArrays = ["prefixItems", "allOf", "anyOf", "oneOf"];

    // Composition uses a stable base for the assembled document without loading any other documents.
    private static readonly Uri DocumentUri = new("https://openapi.invalid/openapi.yaml");

    public static YamlStream Compose(string directory)
    {
        var rootFile = Path.Combine(directory, "openapi.yaml");
        var root = ReadMapping(rootFile);
        foreach (var file in DiscoverFragments(directory))
        {
            MergeFragment(root, ReadMapping(file), file);
        }

        ValidateReferences(root);
        AssignUniqueAnchors(root);
        return new YamlStream(new YamlDocument(root));
    }

    private static void AssignUniqueAnchors(YamlNode root)
    {
        // Loaded aliases share node instances. Anchor names from separate inputs can collide in the output.
        var nextAnchor = 1;
        foreach (var node in EnumerateNodes(root))
        {
            if (!node.Anchor.IsEmpty)
            {
                node.Anchor = new AnchorName("a" + nextAnchor.ToString(CultureInfo.InvariantCulture));
                nextAnchor++;
            }
        }
    }

    private static IEnumerable<YamlNode> EnumerateNodes(YamlNode root)
    {
        var visited = new HashSet<YamlNode>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<YamlNode>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (!visited.Add(node))
            {
                continue;
            }

            yield return node;

            if (node is YamlMappingNode mapping)
            {
                foreach (var (key, value) in mapping.Children)
                {
                    pending.Push(key);
                    pending.Push(value);
                }
            }
            else if (node is YamlSequenceNode sequence)
            {
                foreach (var child in sequence.Children)
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static IEnumerable<string> DiscoverFragments(string directory)
    {
        foreach (var folder in new[] { "shared", "capabilities" })
        {
            var path = Path.Combine(directory, folder);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path).OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(file);
                if (!name.EndsWith(".yaml", StringComparison.Ordinal))
                {
                    continue;
                }

                if (folder == "capabilities" && !Regex.IsMatch(name, @"\ACAP-[0-9]{2}\.yaml\z"))
                {
                    throw new InvalidDataException($"{file}: expected a CAP-xx.yaml capability filename.");
                }

                yield return file;
            }
        }
    }

    private static YamlMappingNode ReadMapping(string file)
    {
        var source = File.ReadAllText(file);
        using var reader = new StringReader(source);
        var yaml = new YamlStream();
        try
        {
            RejectRecursiveAliases(source);
            yaml.Load(reader);
        }
        catch (YamlException error)
        {
            throw new InvalidDataException($"{file}:{error.Start.Line}:{error.Start.Column}: {error.Message}", error);
        }

        if (yaml.Documents.Count != 1)
        {
            throw new InvalidDataException($"{file}: expected one YAML document.");
        }

        var root = RequireMapping(yaml.Documents[0].RootNode, file);
        foreach (var mapping in EnumerateNodes(root).OfType<YamlMappingNode>())
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in mapping.Children.Keys.OfType<YamlScalarNode>())
            {
                if (key.Value is { } name && StringKeyTags.Contains(key.Tag) && !names.Add(name))
                {
                    throw new InvalidDataException(
                        $"{file}:{key.Start.Line}:{key.Start.Column}: duplicate mapping key '{name}'.");
                }
            }
        }

        return root;
    }

    private static void RejectRecursiveAliases(string source)
    {
        using var reader = new StringReader(source);
        var parser = new Parser(reader);
        var anchors = new Dictionary<AnchorName, NodeEvent>();
        var collections = new Stack<NodeEvent>();
        var openCollections = new HashSet<NodeEvent>(ReferenceEqualityComparer.Instance);

        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case AnchorAlias alias:
                    if (!anchors.TryGetValue(alias.Value, out var target))
                    {
                        throw new YamlException(alias.Start, alias.End, $"Undefined YAML alias '*{alias.Value}'.");
                    }

                    if (openCollections.Contains(target))
                    {
                        throw new YamlException(alias.Start, alias.End, $"Recursive YAML alias '*{alias.Value}'.");
                    }

                    break;
                case NodeEvent node:
                    if (!node.Anchor.IsEmpty)
                    {
                        anchors[node.Anchor] = node;
                    }

                    if (node is MappingStart or SequenceStart)
                    {
                        collections.Push(node);
                        openCollections.Add(node);
                    }

                    break;
                case MappingEnd or SequenceEnd:
                    openCollections.Remove(collections.Pop());
                    break;
                case DocumentStart:
                    anchors.Clear();
                    break;
            }
        }
    }

    private static void MergeFragment(YamlMappingNode root, YamlMappingNode fragment, string file)
    {
        foreach (var (key, value) in fragment.Children)
        {
            var section = RequireKey(key, file);
            if (section is "paths" or "components")
            {
                var target = GetOrCreateMapping(root, key, $"{file} {section}");
                foreach (var (group, entries) in RequireMapping(value, $"{file} {section}").Children)
                {
                    var name = RequireKey(group, file);
                    var groupLocation = $"{file} {section}/{name}";
                    if (name.StartsWith("x-", StringComparison.Ordinal) && entries is not YamlMappingNode)
                    {
                        AddEntry(target, group, entries, $"{file} {section}");
                        continue;
                    }

                    var destination = GetOrCreateMapping(target, group, groupLocation);
                    MergeEntries(destination, RequireMapping(entries, groupLocation), groupLocation);
                }
            }
            else if (section.StartsWith("x-", StringComparison.Ordinal))
            {
                if (value is YamlMappingNode entries)
                {
                    var target = GetOrCreateMapping(root, key, $"{file} {section}");
                    MergeEntries(target, entries, $"{file} {section}");
                }
                else
                {
                    AddEntry(root, key, value, file);
                }
            }
            else
            {
                throw new InvalidDataException($"{file}: unsupported fragment section '{section}'.");
            }
        }
    }

    private static YamlMappingNode GetOrCreateMapping(YamlMappingNode parent, YamlNode key, string location)
    {
        if (!TryGetEntry(parent, key, out var value))
        {
            value = new YamlMappingNode();
            parent.Add(key, value);
        }

        var mapping = RequireMapping(value, location);
        mapping.Style = MappingStyle.Block;
        return mapping;
    }

    private static YamlMappingNode RequireMapping(YamlNode node, string location) =>
        node as YamlMappingNode ?? throw new InvalidDataException($"{location}: expected a YAML mapping.");

    private static string RequireKey(YamlNode key, string location) =>
        (key as YamlScalarNode)?.Value ?? throw new InvalidDataException($"{location}: expected a scalar key.");

    private static bool TryGetEntry(
        YamlMappingNode mapping, YamlNode key, [NotNullWhen(true)] out YamlNode? value)
    {
        if (mapping.Children.TryGetValue(key, out value))
        {
            return true;
        }

        // YamlDotNet includes tags in key equality. Compare string spellings without changing emitted tags.
        if (key is YamlScalarNode { Value: { } name } && StringKeyTags.Contains(key.Tag))
        {
            foreach (var tag in StringKeyTags)
            {
                if (tag != key.Tag && mapping.Children.TryGetValue(new YamlScalarNode(name) { Tag = tag }, out value))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void MergeEntries(YamlMappingNode target, YamlMappingNode entries, string location)
    {
        foreach (var (key, value) in entries.Children)
        {
            AddEntry(target, key, value, location);
        }
    }

    private static void AddEntry(YamlMappingNode target, YamlNode key, YamlNode value, string location)
    {
        var name = RequireKey(key, location);
        if (TryGetEntry(target, key, out _))
        {
            throw new InvalidDataException($"{location}: duplicate entry '{name}'.");
        }

        target.Add(key, value);
    }

    private sealed class SchemaResource(Uri uri, YamlNode root, string location)
    {
        public Uri Uri { get; } = uri;
        public YamlNode Root { get; } = root;
        public string Location { get; } = location;
        public Dictionary<string, YamlNode> Anchors { get; } = new(StringComparer.Ordinal);
    }

    private enum ReferenceContext
    {
        Document,
        Components,
        Paths,
        PathItem,
        Operation,
        Callback,
        Response,
        Responses,
        Link,
        Parameter,
        Example,
        RequestBody,
        Header,
        SecurityScheme,
        MediaType,
        Encoding,
        Schema,
        WorkspaceMetadata
    }

    private static void ValidateReferences(YamlNode root)
    {
        var document = new SchemaResource(DocumentUri, root, "#");
        var resources = new Dictionary<Uri, SchemaResource> { [document.Uri] = document };
        var references = new List<(SchemaResource Resource, string Reference, string Location)>();
        var objectReferences = new List<(ReferenceContext Context, YamlNode Value, string Location)>();
        var discriminators = new List<(YamlNode Value, string Location)>();
        var objectTypes = new Dictionary<string, ReferenceContext>(StringComparer.Ordinal);
        var operationIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var links = new List<(string Field, YamlNode Target, string Location)>();
        // Index locations and schema resources before checking references that can point forward.
        CollectReferences(root, "#", document, ReferenceContext.Document);

        foreach (var (resource, reference, location) in references)
        {
            if (!ResolvesSchemaReference(resources, objectTypes, resource, reference))
            {
                throw new InvalidDataException($"{location}: unresolved reference '{reference}'.");
            }
        }

        foreach (var (context, value, location) in objectReferences)
        {
            var reference = (value as YamlScalarNode)?.Value;
            if (reference is null || !TryResolveDocumentPointer(document, reference, out var pointer) ||
                (context != ReferenceContext.WorkspaceMetadata && !HasType(objectTypes, "#" + pointer, context)))
            {
                throw new InvalidDataException(
                    $"{location}: unresolved reference '{reference ?? value.NodeType.ToString()}'.");
            }
        }

        foreach (var (value, location) in discriminators)
        {
            ValidateDiscriminatorMapping(resources, objectTypes, document, value, location);
        }

        foreach (var (field, value, location) in links)
        {
            var target = (value as YamlScalarNode)?.Value;
            if (field == "operationRef")
            {
                if (target is null ||
                    !TryResolveDocumentPointer(document, target, out var pointer) ||
                    !HasType(objectTypes, "#" + pointer, ReferenceContext.Operation))
                {
                    throw new InvalidDataException(
                        $"{location}: unresolved reference '{target ?? value.NodeType.ToString()}' to an Operation Object.");
                }
            }
            else
            {
                var count = string.IsNullOrEmpty(target) ? 0 : operationIds.GetValueOrDefault(target);
                if (count != 1)
                {
                    var reason = count == 0 ? "unresolved" : "ambiguous";
                    throw new InvalidDataException(
                        $"{location}: {reason} operation ID '{target ?? value.NodeType.ToString()}'.");
                }
            }
        }

        void CollectReferences(
            YamlNode node, string location, SchemaResource resource, ReferenceContext context)
        {
            if (context == ReferenceContext.WorkspaceMetadata && node is YamlSequenceNode)
            {
                CollectArray(node, location, resource, context);
                return;
            }

            if (node is not YamlMappingNode mapping)
            {
                if (context == ReferenceContext.Schema && IsBooleanSchema(node))
                {
                    IndexObject(location, context);
                }

                return;
            }

            IndexObject(location, context);
            if (context == ReferenceContext.Schema)
            {
                resource = RegisterSchemaResource(resources, resource, mapping, location);
            }
            else if (context == ReferenceContext.Operation &&
                TryGetEntry(mapping, new YamlScalarNode("operationId"), out var id) &&
                id is YamlScalarNode { Value: { Length: > 0 } operationId })
            {
                operationIds[operationId] = operationIds.GetValueOrDefault(operationId) + 1;
            }

            foreach (var (key, value) in mapping.Children)
            {
                var name = RequireKey(key, location);
                var childLocation = $"{location}/{EncodePointerToken(name)}";
                if (context == ReferenceContext.WorkspaceMetadata)
                {
                    if (name is "$ref" or "operationRef")
                    {
                        objectReferences.Add((context, value, childLocation));
                    }
                    else
                    {
                        CollectReferences(value, childLocation, resource, context);
                    }

                    continue;
                }

                if (name.StartsWith("x-", StringComparison.Ordinal))
                {
                    if (context == ReferenceContext.Document && name == "x-workspace")
                    {
                        CollectReferences(value, childLocation, resource, ReferenceContext.WorkspaceMetadata);
                    }

                    continue;
                }

                if (context == ReferenceContext.Schema)
                {
                    switch (name)
                    {
                        case "$ref" or "$dynamicRef":
                            if (value is not YamlScalarNode { Value: { } reference })
                            {
                                throw new InvalidDataException(
                                    $"{childLocation}: unresolved reference '{value.NodeType}'.");
                            }

                            references.Add((resource, reference, childLocation));
                            break;
                        case "discriminator":
                            discriminators.Add((value, childLocation));
                            break;
                        case var _ when NamedSubschemas.Contains(name):
                            CollectEntries(value, childLocation, resource, context);
                            break;
                        case var _ when SubschemaArrays.Contains(name):
                            CollectArray(value, childLocation, resource, context);
                            break;
                        case var _ when SubschemaFields.Contains(name):
                            CollectReferences(value, childLocation, resource, context);
                            break;
                    }

                    continue;
                }

                if (name == "$ref" && CanReference(context))
                {
                    objectReferences.Add((context, value, childLocation));
                    continue;
                }

                if (context == ReferenceContext.Link && name is ("operationRef" or "operationId"))
                {
                    links.Add((name, value, childLocation));
                    continue;
                }

                var objectContext = (context, name) switch
                {
                    (ReferenceContext.Document, "components") => ReferenceContext.Components,
                    (ReferenceContext.Document, "paths") => ReferenceContext.Paths,
                    (ReferenceContext.Paths, _) when name.StartsWith('/') => ReferenceContext.PathItem,
                    (ReferenceContext.PathItem, _) when HttpMethods.Contains(name) => ReferenceContext.Operation,
                    (ReferenceContext.Callback, _) => ReferenceContext.PathItem,
                    (ReferenceContext.Operation, "responses") => ReferenceContext.Responses,
                    (ReferenceContext.Responses, _) => ReferenceContext.Response,
                    (ReferenceContext.Operation, "requestBody") => ReferenceContext.RequestBody,
                    (ReferenceContext.Header or ReferenceContext.Parameter or ReferenceContext.MediaType, "schema") =>
                        ReferenceContext.Schema,
                    _ => (ReferenceContext?)null
                };
                if (objectContext is { } child)
                {
                    CollectReferences(value, childLocation, resource, child);
                    continue;
                }

                if (context is (ReferenceContext.PathItem or ReferenceContext.Operation) && name == "parameters")
                {
                    CollectArray(value, childLocation, resource, ReferenceContext.Parameter);
                    continue;
                }

                var entryContext = (context, name) switch
                {
                    (ReferenceContext.Document, "webhooks") or (ReferenceContext.Components, "pathItems") =>
                        ReferenceContext.PathItem,
                    (ReferenceContext.Components, "schemas") => ReferenceContext.Schema,
                    (ReferenceContext.Components, "responses") => ReferenceContext.Response,
                    (ReferenceContext.Components, "parameters") => ReferenceContext.Parameter,
                    (ReferenceContext.Components, "requestBodies") => ReferenceContext.RequestBody,
                    (ReferenceContext.Components, "securitySchemes") => ReferenceContext.SecurityScheme,
                    (ReferenceContext.Components or ReferenceContext.Operation, "callbacks") => ReferenceContext.Callback,
                    (ReferenceContext.Components or ReferenceContext.Response, "links") => ReferenceContext.Link,
                    (ReferenceContext.Components or ReferenceContext.Response or ReferenceContext.Encoding, "headers") =>
                        ReferenceContext.Header,
                    (ReferenceContext.Components or ReferenceContext.Header or ReferenceContext.Parameter
                        or ReferenceContext.MediaType, "examples") => ReferenceContext.Example,
                    (ReferenceContext.Header or ReferenceContext.Parameter or ReferenceContext.RequestBody
                        or ReferenceContext.Response, "content") => ReferenceContext.MediaType,
                    (ReferenceContext.MediaType, "encoding") => ReferenceContext.Encoding,
                    _ => (ReferenceContext?)null
                };
                if (entryContext is { } entry)
                {
                    CollectEntries(value, childLocation, resource, entry);
                }
            }
        }

        void IndexObject(string location, ReferenceContext context)
        {
            if (!objectTypes.TryAdd(location, context))
            {
                throw new InvalidDataException($"{location}: multiple objects use the same JSON Pointer.");
            }
        }

        void CollectEntries(YamlNode node, string location, SchemaResource resource, ReferenceContext context)
        {
            if (node is YamlMappingNode mapping)
            {
                foreach (var (key, value) in mapping.Children)
                {
                    var name = EncodePointerToken(RequireKey(key, location));
                    CollectReferences(value, $"{location}/{name}", resource, context);
                }
            }
        }

        void CollectArray(YamlNode node, string location, SchemaResource resource, ReferenceContext context)
        {
            if (node is YamlSequenceNode sequence)
            {
                for (var index = 0; index < sequence.Children.Count; index++)
                {
                    CollectReferences(sequence.Children[index], $"{location}/{index}", resource, context);
                }
            }
        }
    }

    private static bool CanReference(ReferenceContext context) => context is
        ReferenceContext.PathItem or ReferenceContext.Callback or ReferenceContext.Response or ReferenceContext.Link
        or ReferenceContext.Parameter or ReferenceContext.Example or ReferenceContext.RequestBody
        or ReferenceContext.Header or ReferenceContext.SecurityScheme;

    private static bool IsBooleanSchema(YamlNode node) =>
        node is YamlScalarNode { Value: "true" or "True" or "TRUE" or "false" or "False" or "FALSE" } scalar &&
        (scalar.Tag == new TagName("tag:yaml.org,2002:bool") ||
            (scalar.Tag.IsEmpty && scalar.Style == ScalarStyle.Plain));

    private static bool HasType(
        Dictionary<string, ReferenceContext> objectTypes, string location, ReferenceContext context) =>
        objectTypes.TryGetValue(location, out var actual) && actual == context;

    private static SchemaResource RegisterSchemaResource(
        Dictionary<Uri, SchemaResource> resources, SchemaResource resource, YamlMappingNode schema, string location)
    {
        if (TryGetEntry(schema, new YamlScalarNode("$id"), out var id))
        {
            if (id is not YamlScalarNode { Value: { } identifier }
                || !TryResolveResourceUri(resource.Uri, identifier, out var uri, out var fragment)
                || fragment.Length != 0)
            {
                throw new InvalidDataException($"{location}/$id: expected a schema resource URI without a nonempty fragment.");
            }

            if (!resources.TryGetValue(uri, out var declaredResource))
            {
                declaredResource = new SchemaResource(uri, schema, location);
                resources.Add(uri, declaredResource);
            }

            if (!ReferenceEquals(declaredResource.Root, schema))
            {
                throw new InvalidDataException($"{location}/$id: duplicate schema resource URI '{identifier}'.");
            }

            resource = declaredResource;
        }

        foreach (var keyword in new[] { "$anchor", "$dynamicAnchor" })
        {
            if (!TryGetEntry(schema, new YamlScalarNode(keyword), out var value))
            {
                continue;
            }

            if (value is not YamlScalarNode { Value: { } anchor } ||
                !Regex.IsMatch(anchor, @"\A[A-Za-z_][-A-Za-z0-9._]*\z"))
            {
                throw new InvalidDataException($"{location}/{keyword}: invalid schema anchor.");
            }

            if (!resource.Anchors.TryAdd(anchor, schema) && !ReferenceEquals(resource.Anchors[anchor], schema))
            {
                throw new InvalidDataException($"{location}/{keyword}: duplicate schema anchor '{anchor}'.");
            }
        }

        return resource;
    }

    private static bool ResolvesSchemaReference(
        Dictionary<Uri, SchemaResource> resources, Dictionary<string, ReferenceContext> objectTypes,
        SchemaResource scope, string reference)
    {
        if (!TryResolveResourceUri(scope.Uri, reference, out var uri, out var encodedFragment) ||
            !resources.TryGetValue(uri, out var target))
        {
            return false;
        }

        var fragment = Uri.UnescapeDataString(encodedFragment);
        if (fragment.Length > 0 && !fragment.StartsWith('/'))
        {
            return target.Anchors.ContainsKey(fragment);
        }

        return HasType(objectTypes, target.Location + fragment, ReferenceContext.Schema) &&
            ResolvesPointer(target.Root, fragment);
    }

    private static bool TryResolveResourceUri(
        Uri baseUri, string reference, [NotNullWhen(true)] out Uri? uri, out string fragment)
    {
        var separator = reference.IndexOf('#');
        var resource = separator < 0 ? reference : reference[..separator];
        fragment = separator < 0 ? "" : reference[(separator + 1)..];
        uri = null;
        if (Regex.IsMatch(reference, "%(?![0-9A-Fa-f]{2})"))
        {
            return false;
        }

        if (resource.Length == 0)
        {
            uri = baseUri;
            return true;
        }

        return Uri.TryCreate(baseUri, resource, out uri);
    }

    private static void ValidateDiscriminatorMapping(
        Dictionary<Uri, SchemaResource> resources, Dictionary<string, ReferenceContext> objectTypes,
        SchemaResource document, YamlNode node, string location)
    {
        if (node is not YamlMappingNode discriminator ||
            !TryGetEntry(discriminator, new YamlScalarNode("mapping"), out var mapping))
        {
            return;
        }

        var mappingLocation = $"{location}/mapping";
        foreach (var (key, value) in RequireMapping(mapping, mappingLocation).Children)
        {
            var target = (value as YamlScalarNode)?.Value;
            if (string.IsNullOrEmpty(target) || target == "#" ||
                !ResolvesDiscriminatorTarget(resources, objectTypes, document, target))
            {
                var name = EncodePointerToken(RequireKey(key, mappingLocation));
                throw new InvalidDataException(
                    $"{mappingLocation}/{name}: unresolved discriminator target '{target ?? value.NodeType.ToString()}'.");
            }
        }
    }

    private static bool ResolvesDiscriminatorTarget(
        Dictionary<Uri, SchemaResource> resources, Dictionary<string, ReferenceContext> objectTypes,
        SchemaResource document, string target)
    {
        var componentPointer = $"/components/schemas/{EncodePointerToken(target)}";
        return (!target.StartsWith('#') && HasType(objectTypes, "#" + componentPointer, ReferenceContext.Schema) &&
            ResolvesPointer(document.Root, componentPointer)) ||
            ResolvesSchemaReference(resources, objectTypes, document, target);
    }

    private static string EncodePointerToken(string value) =>
        value.Replace("~", "~0").Replace("/", "~1");

    private static bool TryResolveDocumentPointer(SchemaResource document, string reference, out string pointer)
    {
        pointer = "";
        if (reference.Length == 0 ||
            !TryResolveResourceUri(document.Uri, reference, out var uri, out var fragment) || uri != document.Uri)
        {
            return false;
        }

        pointer = Uri.UnescapeDataString(fragment);
        return ResolvesPointer(document.Root, pointer);
    }

    private static bool ResolvesPointer(YamlNode root, string pointer)
    {
        if (pointer.Length == 0)
        {
            return true;
        }

        if (!pointer.StartsWith('/'))
        {
            return false;
        }

        var current = root;
        foreach (var encoded in pointer[1..].Split('/'))
        {
            if (Regex.IsMatch(encoded, "~(?![01])"))
            {
                return false;
            }

            var token = encoded.Replace("~1", "/").Replace("~0", "~");
            if (current is YamlMappingNode mapping && TryGetEntry(mapping, new YamlScalarNode(token), out var child))
            {
                current = child;
            }
            else if (current is YamlSequenceNode sequence
                && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && token == index.ToString(CultureInfo.InvariantCulture)
                && index < sequence.Children.Count)
            {
                current = sequence.Children[index];
            }
            else
            {
                return false;
            }
        }

        return true;
    }
}

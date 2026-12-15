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

    private static readonly HashSet<string> NamedEntries =
    [
        "schemas", "parameters", "examples", "requestBodies", "headers",
        "securitySchemes", "links", "callbacks", "pathItems", "content", "encoding", "mapping"
    ];

    private static readonly HashSet<string> LiteralFields =
        ["example", "value", "default", "enum", "const", "externalValue"];

    private static readonly HashSet<string> NamedSubschemas =
        ["properties", "patternProperties", "$defs", "definitions", "dependentSchemas"];

    private static readonly HashSet<string> SubschemaFields =
    [
        "additionalProperties", "unevaluatedProperties", "propertyNames",
        "items", "prefixItems", "contains", "unevaluatedItems",
        "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "contentSchema"
    ];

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
        using var reader = File.OpenText(file);
        var yaml = new YamlStream();
        try
        {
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
                    var groupLocation = $"{file} {section}/{RequireKey(group, file)}";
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

    private sealed class SchemaResource(Uri uri, YamlNode root)
    {
        public Uri Uri { get; } = uri;
        public YamlNode Root { get; } = root;
        public Dictionary<string, YamlNode> Anchors { get; } = new(StringComparer.Ordinal);
    }

    private enum ReferenceContext
    {
        OpenApi,
        NamedEntries,
        Response,
        NamedResponses,
        Link,
        NamedLinks,
        Schema,
        NamedSchemas,
        WorkspaceMetadata
    }

    private static void ValidateReferences(YamlNode root)
    {
        var document = new SchemaResource(DocumentUri, root);
        var resources = new Dictionary<Uri, SchemaResource> { [document.Uri] = document };
        var references = new List<(SchemaResource Resource, string Reference, string Location)>();
        // Index every resource and anchor before checking references, which can point forward across fragments.
        CollectReferences(root, "#", document, ReferenceContext.OpenApi);

        foreach (var (resource, reference, location) in references)
        {
            if (!ResolvesSchemaReference(resources, resource, reference))
            {
                throw new InvalidDataException($"{location}: unresolved reference '{reference}'.");
            }
        }

        void CollectReferences(
            YamlNode node, string location, SchemaResource resource, ReferenceContext context)
        {
            if (node is YamlSequenceNode sequence)
            {
                var itemContext = context == ReferenceContext.NamedEntries ? ReferenceContext.OpenApi : context;
                for (var index = 0; index < sequence.Children.Count; index++)
                {
                    CollectReferences(sequence.Children[index], $"{location}/{index}", resource, itemContext);
                }

                return;
            }

            if (node is not YamlMappingNode mapping)
            {
                return;
            }

            if (context == ReferenceContext.Schema)
            {
                resource = RegisterSchemaResource(resources, resource, mapping, location);
            }

            foreach (var (key, value) in mapping.Children)
            {
                var name = RequireKey(key, location);
                var childLocation = $"{location}/{EncodePointerToken(name)}";
                var entryContext = context switch
                {
                    ReferenceContext.NamedEntries => ReferenceContext.OpenApi,
                    ReferenceContext.NamedResponses => ReferenceContext.Response,
                    ReferenceContext.NamedLinks => ReferenceContext.Link,
                    ReferenceContext.NamedSchemas => ReferenceContext.Schema,
                    _ => (ReferenceContext?)null
                };
                if (entryContext is { } entry)
                {
                    CollectReferences(value, childLocation, resource, entry);
                    continue;
                }

                if (context == ReferenceContext.Schema && name is ("$ref" or "$dynamicRef"))
                {
                    if (value is not YamlScalarNode { Value: { } reference })
                    {
                        throw new InvalidDataException($"{childLocation}: unresolved reference '{value.NodeType}'.");
                    }

                    references.Add((resource, reference, childLocation));
                    continue;
                }

                if (name is ("$ref" or "operationRef"))
                {
                    var reference = (value as YamlScalarNode)?.Value;
                    if (reference is null || !ResolvesDocumentPointer(root, reference))
                    {
                        throw new InvalidDataException($"{childLocation}: unresolved reference '{reference ?? value.NodeType.ToString()}'.");
                    }

                    continue;
                }

                if (context == ReferenceContext.Schema && name == "discriminator")
                {
                    ValidateDiscriminatorMapping(root, value, childLocation);
                }

                var childContext = context switch
                {
                    ReferenceContext.WorkspaceMetadata => ReferenceContext.WorkspaceMetadata,
                    ReferenceContext.Schema when NamedSubschemas.Contains(name) => ReferenceContext.NamedSchemas,
                    ReferenceContext.Schema when SubschemaFields.Contains(name) => ReferenceContext.Schema,
                    ReferenceContext.Schema => (ReferenceContext?)null,
                    ReferenceContext.Link when name is "requestBody" or "parameters" => null,
                    _ when LiteralFields.Contains(name) => null,
                    _ when childLocation == "#/x-workspace" => ReferenceContext.WorkspaceMetadata,
                    _ when childLocation == "#/components/schemas" => ReferenceContext.NamedSchemas,
                    _ when name == "schema" => ReferenceContext.Schema,
                    _ when name == "responses" => ReferenceContext.NamedResponses,
                    ReferenceContext.Response when name == "links" => ReferenceContext.NamedLinks,
                    _ when childLocation == "#/components/links" => ReferenceContext.NamedLinks,
                    _ when NamedEntries.Contains(name) => ReferenceContext.NamedEntries,
                    _ => ReferenceContext.OpenApi
                };

                if (childContext is { } child)
                {
                    CollectReferences(value, childLocation, resource, child);
                }
            }
        }
    }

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
                declaredResource = new SchemaResource(uri, schema);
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
        Dictionary<Uri, SchemaResource> resources, SchemaResource scope, string reference)
    {
        if (!TryResolveResourceUri(scope.Uri, reference, out var uri, out var encodedFragment) ||
            !resources.TryGetValue(uri, out var target))
        {
            return false;
        }

        var fragment = Uri.UnescapeDataString(encodedFragment);
        return fragment.Length == 0 || (fragment.StartsWith('/')
            ? ResolvesPointer(target.Root, fragment)
            : target.Anchors.ContainsKey(fragment));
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

    private static void ValidateDiscriminatorMapping(YamlNode root, YamlNode node, string location)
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
            var reference = target?.StartsWith('#') == true
                ? target
                : $"#/components/schemas/{Uri.EscapeDataString(EncodePointerToken(target ?? ""))}";
            if (string.IsNullOrEmpty(target) || reference == "#" || !ResolvesDocumentPointer(root, reference))
            {
                var name = EncodePointerToken(RequireKey(key, mappingLocation));
                throw new InvalidDataException(
                    $"{mappingLocation}/{name}: unresolved discriminator target '{target ?? value.NodeType.ToString()}'.");
            }
        }
    }

    private static string EncodePointerToken(string value) =>
        value.Replace("~", "~0").Replace("/", "~1");

    private static bool ResolvesDocumentPointer(YamlNode root, string reference) =>
        reference.StartsWith('#') && !Regex.IsMatch(reference, "%(?![0-9A-Fa-f]{2})") &&
        ResolvesPointer(root, Uri.UnescapeDataString(reference[1..]));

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

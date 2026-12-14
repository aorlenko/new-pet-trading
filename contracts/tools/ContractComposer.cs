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
        "schemas", "responses", "parameters", "examples", "requestBodies", "headers",
        "securitySchemes", "links", "callbacks", "pathItems", "properties", "patternProperties",
        "$defs", "definitions", "dependentSchemas", "content", "encoding", "mapping"
    ];

    private static readonly HashSet<string> LiteralFields =
        ["example", "value", "default", "enum", "const", "externalValue"];

    private static readonly HashSet<string> SubschemaFields =
    [
        "properties", "patternProperties", "$defs", "definitions", "dependentSchemas",
        "additionalProperties", "unevaluatedProperties", "propertyNames",
        "items", "prefixItems", "contains", "unevaluatedItems",
        "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "contentSchema"
    ];

    public static YamlStream Compose(string directory)
    {
        var rootFile = Path.Combine(directory, "openapi.yaml");
        var root = ReadMapping(rootFile);
        foreach (var file in DiscoverFragments(directory))
        {
            MergeFragment(root, ReadMapping(file), file);
        }

        ValidateReferences(root, root, "#");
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

    private static void ValidateReferences(
        YamlNode root, YamlNode node, string location, bool namedEntries = false, bool inSchema = false)
    {
        if (node is YamlSequenceNode sequence)
        {
            for (var index = 0; index < sequence.Children.Count; index++)
            {
                ValidateReferences(root, sequence.Children[index], $"{location}/{index}", inSchema: inSchema);
            }
        }
        else if (node is YamlMappingNode mapping)
        {
            foreach (var (key, value) in mapping.Children)
            {
                var name = RequireKey(key, location);
                var childLocation = $"{location}/{EncodePointerToken(name)}";
                if (!namedEntries && (LiteralFields.Contains(name) || (inSchema && name == "examples")))
                {
                    continue;
                }

                if (!namedEntries && (name is "$ref" or "operationRef" || (inSchema && name == "$dynamicRef")))
                {
                    var reference = (value as YamlScalarNode)?.Value;
                    if (reference is null || !Resolves(root, reference))
                    {
                        throw new InvalidDataException($"{childLocation}: unresolved reference '{reference ?? value.NodeType.ToString()}'.");
                    }
                }
                else
                {
                    if (!namedEntries && inSchema && name == "discriminator")
                    {
                        ValidateDiscriminatorMapping(root, value, childLocation);
                    }

                    var childInSchema = inSchema
                        ? namedEntries || SubschemaFields.Contains(name)
                        : !namedEntries && (name == "schema" || childLocation == "#/components/schemas");
                    ValidateReferences(root, value, childLocation, !namedEntries && NamedEntries.Contains(name), childInSchema);
                }
            }
        }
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
            if (string.IsNullOrEmpty(target) || reference == "#" || !Resolves(root, reference))
            {
                var name = EncodePointerToken(RequireKey(key, mappingLocation));
                throw new InvalidDataException(
                    $"{mappingLocation}/{name}: unresolved discriminator target '{target ?? value.NodeType.ToString()}'.");
            }
        }
    }

    private static string EncodePointerToken(string value) =>
        value.Replace("~", "~0").Replace("/", "~1");

    private static bool Resolves(YamlNode root, string reference)
    {
        if (!reference.StartsWith('#') || Regex.IsMatch(reference, "%(?![0-9A-Fa-f]{2})"))
        {
            return false;
        }

        var pointer = Uri.UnescapeDataString(reference[1..]);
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

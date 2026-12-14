using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

internal static class ContractComposer
{
    private static readonly HashSet<string> NamedEntries =
    [
        "schemas", "responses", "parameters", "examples", "requestBodies", "headers",
        "securitySchemes", "links", "callbacks", "pathItems", "properties", "patternProperties",
        "$defs", "dependentSchemas", "content", "encoding", "mapping"
    ];

    private static readonly HashSet<string> LiteralFields =
        ["example", "value", "default", "enum", "const", "externalValue"];

    public static YamlStream Compose(string directory)
    {
        var rootFile = Path.Combine(directory, "openapi.yaml");
        var root = ReadMapping(rootFile);
        foreach (var file in DiscoverFragments(directory))
        {
            MergeFragment(root, ReadMapping(file), file);
        }

        ValidateReferences(root, root, "#");
        return new YamlStream(new YamlDocument(root));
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

        return RequireMapping(yaml.Documents[0].RootNode, file);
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
        if (!parent.Children.TryGetValue(key, out var value))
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
        if (target.Children.ContainsKey(key))
        {
            throw new InvalidDataException($"{location}: duplicate entry '{name}'.");
        }

        target.Add(key, value);
    }

    private static void ValidateReferences(YamlNode root, YamlNode node, string location, bool namedEntries = false)
    {
        if (node is YamlSequenceNode sequence)
        {
            for (var index = 0; index < sequence.Children.Count; index++)
            {
                ValidateReferences(root, sequence.Children[index], $"{location}/{index}");
            }
        }
        else if (node is YamlMappingNode mapping)
        {
            foreach (var (key, value) in mapping.Children)
            {
                var name = RequireKey(key, location);
                var childLocation = $"{location}/{EncodePointerToken(name)}";
                if (!namedEntries && name is "$ref" or "operationRef")
                {
                    var reference = (value as YamlScalarNode)?.Value;
                    if (reference is null || !Resolves(root, reference))
                    {
                        throw new InvalidDataException($"{childLocation}: unresolved reference '{reference ?? value.NodeType.ToString()}'.");
                    }
                }
                else if (namedEntries || !LiteralFields.Contains(name))
                {
                    ValidateReferences(root, value, childLocation, !namedEntries && NamedEntries.Contains(name));
                }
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
            if (current is YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlScalarNode(token), out var child))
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

using YamlDotNet.Core;

const string source = "contracts/v1";
const string output = "contracts/tools/obj/composed/openapi.yaml";

try
{
    var document = ContractComposer.Compose(source);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    var temporary = $"{output}.{Guid.NewGuid():N}.tmp";
    try
    {
        using (var writer = new StreamWriter(temporary) { NewLine = "\n" })
        {
            document.Save(writer, assignAnchors: false);
        }

        File.Move(temporary, output, overwrite: true);
    }
    finally
    {
        File.Delete(temporary);
    }

    Console.WriteLine($"Composed {output}");
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or YamlException)
{
    Console.Error.WriteLine($"Contract composition failed: {error.Message}");
    return 1;
}

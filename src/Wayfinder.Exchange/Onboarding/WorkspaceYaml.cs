using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>The only deserializer for a workspace's files: camelCase keys, declared enum names, no anchors or aliases.</summary>
public static class WorkspaceYaml
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithEnumNamingConvention(NullNamingConvention.Instance)
        .Build();

    /// <exception cref="MappingBlueprintYamlException">The text is not well formed.</exception>
    public static T Deserialize<T>(string yaml, string what)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        if (yaml.Length > MappingBlueprintYaml.MaxLength)
        {
            throw new MappingBlueprintYamlException($"The {what} is longer than {MappingBlueprintYaml.MaxLength} characters.");
        }

        try
        {
            return Deserializer.Deserialize<T>(new MappingBlueprintYaml.NoAliasParser(new Parser(new StringReader(yaml))))
                ?? throw new MappingBlueprintYamlException($"The {what} is empty.");
        }
        catch (YamlException ex)
        {
            throw new MappingBlueprintYamlException($"The {what}, line {ex.Start.Line}, column {ex.Start.Column}: {ex.InnerException?.Message ?? ex.Message}");
        }
    }
}

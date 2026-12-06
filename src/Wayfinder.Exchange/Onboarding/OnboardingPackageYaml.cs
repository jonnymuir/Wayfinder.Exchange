using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>The only deserializer for <see cref="OnboardingPackage"/>: camelCase keys, no anchors or aliases.</summary>
public static class OnboardingPackageYaml
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    /// <exception cref="MappingBlueprintYamlException">The text is not a well-formed onboarding package.</exception>
    public static OnboardingPackage Deserialize(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        if (yaml.Length > MappingBlueprintYaml.MaxLength)
        {
            throw new MappingBlueprintYamlException($"The package is longer than {MappingBlueprintYaml.MaxLength} characters.");
        }

        try
        {
            return Deserializer.Deserialize<OnboardingPackage>(new MappingBlueprintYaml.NoAliasParser(new Parser(new StringReader(yaml))))
                ?? throw new MappingBlueprintYamlException("The document is empty.");
        }
        catch (YamlException ex)
        {
            throw new MappingBlueprintYamlException($"Line {ex.Start.Line}, column {ex.Start.Column}: {ex.InnerException?.Message ?? ex.Message}");
        }
    }
}

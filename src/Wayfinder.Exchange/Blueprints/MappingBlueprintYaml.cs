using System.Security.Cryptography;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>
/// The only (de)serializer for <see cref="MappingBlueprint"/>. Keys are camelCase and enum values
/// are written as declared, matching Wayfinder's service blueprint YAML.
/// </summary>
public static class MappingBlueprintYaml
{
    /// <summary>Blueprints are small; anything larger is refused before parsing.</summary>
    public const int MaxLength = 1_000_000;

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithEnumNamingConvention(NullNamingConvention.Instance)
        .Build();

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithEnumNamingConvention(NullNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .WithIndentedSequences()
        .DisableAliases()
        .Build();

    /// <exception cref="MappingBlueprintYamlException">The text is not a well-formed mapping blueprint.</exception>
    public static MappingBlueprint Deserialize(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        if (yaml.Length > MaxLength)
        {
            throw new MappingBlueprintYamlException($"The blueprint is longer than {MaxLength} characters.");
        }

        try
        {
            return Deserializer.Deserialize<MappingBlueprint>(new NoAliasParser(new Parser(new StringReader(yaml))))
                ?? throw new MappingBlueprintYamlException("The document is empty.");
        }
        catch (YamlException ex)
        {
            throw new MappingBlueprintYamlException($"Line {ex.Start.Line}, column {ex.Start.Column}: {ex.InnerException?.Message ?? ex.Message}");
        }
    }

    public static string Serialize(MappingBlueprint blueprint) => Serializer.Serialize(blueprint);

    /// <summary>The SHA-256 of the blueprint text exactly as authored, recorded with every result as lineage.</summary>
    public static string Hash(string yaml) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(yaml)));

    /// <summary>
    /// Refuses YAML anchors and aliases. A blueprint never needs them, and an alias can expand a
    /// small document into an enormous object graph.
    /// </summary>
    internal sealed class NoAliasParser(IParser inner) : IParser
    {
        public ParsingEvent? Current => inner.Current;

        public bool MoveNext()
        {
            if (!inner.MoveNext())
            {
                return false;
            }

            if (inner.Current is AnchorAlias || inner.Current is NodeEvent { Anchor.IsEmpty: false })
            {
                throw new YamlException(inner.Current.Start, inner.Current.End, "Anchors and aliases are not allowed in a mapping blueprint.");
            }

            return true;
        }
    }
}

public sealed class MappingBlueprintYamlException(string message) : Exception(message);

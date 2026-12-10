using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A workspace file that is not well-formed YAML, is empty, or is too long.</summary>
public sealed class WorkspaceYamlException(string message, int? line = null) : Exception(message)
{
    /// <summary>The line the text stops being well-formed YAML on, when it is one.</summary>
    public int? Line { get; } = line;

    /// <summary>Which file it is, as <see cref="WorkspaceYaml.Deserialize"/> was told: <c>onboarding</c>, <c>mapping</c>, <c>source profile</c> or <c>workspace</c>.</summary>
    public string? What { get; init; }
}

/// <summary>The only deserializer for a workspace's files: camelCase keys, declared enum names, no anchors or aliases.</summary>
public static partial class WorkspaceYaml
{
    /// <summary>A workspace file is small; anything larger is refused before parsing.</summary>
    public const int MaxLength = 1_000_000;

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithEnumNamingConvention(NullNamingConvention.Instance)
        .Build();

    /// <exception cref="WorkspaceYamlException">The text is not well formed.</exception>
    public static T Deserialize<T>(string yaml, string what)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        if (yaml.Length > MaxLength)
        {
            throw new WorkspaceYamlException($"The {what} is longer than {MaxLength} characters.");
        }

        try
        {
            return Deserializer.Deserialize<T>(new NoAliasParser(new Parser(new StringReader(yaml))))
                ?? throw new WorkspaceYamlException($"The {what} is empty.");
        }
        catch (YamlException ex)
        {
            throw new WorkspaceYamlException($"The {what}, line {ex.Start.Line}, column {ex.Start.Column}: {Explain(ex.InnerException?.Message ?? ex.Message)}", (int)ex.Start.Line) { What = what };
        }
    }

    [GeneratedRegex(@"^Property '(?<name>.*)' not found on type '(?<type>[\w.]+)'\.$", RegexOptions.CultureInvariant)]
    private static partial Regex UnknownField();

    /// <summary>
    /// The parser's message in the file's own terms: a key the file does not have says which keys it can have there,
    /// and one that reads like the end of a sentence is most often a comma inside <c>{ }</c> that ended a value early.
    /// </summary>
    private static string Explain(string message)
    {
        if (UnknownField().Match(message) is not { Success: true } match)
        {
            return message;
        }

        var name = match.Groups["name"].Value;
        var fields = typeof(WorkspaceYaml).Assembly.GetType(match.Groups["type"].Value)?
            .GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite)
            .Select(p => CamelCaseNamingConvention.Instance.Apply(p.Name)) ?? [];
        var known = string.Join(", ", fields);
        var comma = name.Contains(' ', StringComparison.Ordinal)
            ? " It reads like the rest of a value: inside { } a comma ends a value, so quote a value that has one."
            : "";
        return $"'{name}' is not a key here{(known.Length > 0 ? $"; the keys are {known}" : "")}.{comma}";
    }

    /// <summary>The SHA-256 of a file's text exactly as written, recorded with every run as lineage.</summary>
    public static string Hash(string yaml) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(yaml)));

    /// <summary>
    /// Refuses YAML anchors and aliases. A workspace file never needs them, and an alias can expand a small
    /// document into an enormous object graph.
    /// </summary>
    private sealed class NoAliasParser(IParser inner) : IParser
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
                throw new YamlException(inner.Current.Start, inner.Current.End, "Anchors and aliases are not allowed in a workspace file.");
            }

            return true;
        }
    }
}

using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Changes one value in a YAML document's text and nothing else, so comments, ordering and layout survive
/// and a diff shows exactly the change. The value is found by its path of mapping keys, such as
/// <c>targets / people / columns / first_name</c>, and must already exist as a single value.
/// </summary>
public static partial class YamlText
{
    [GeneratedRegex(@"^[A-Za-z_(][A-Za-z0-9_ (),.+*/<>=!-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    /// <exception cref="KeyNotFoundException">No single value has that path.</exception>
    public static string ReplaceValue(string yaml, IReadOnlyList<string> path, string value)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);
        var (start, end) = Find(yaml, path) ?? throw new KeyNotFoundException($"The document has no value at {string.Join(" / ", path)}.");
        return string.Concat(yaml.AsSpan(0, start), Quote(value), yaml.AsSpan(end));
    }

    /// <summary>A value as YAML: plain when it is safely plain, otherwise double-quoted.</summary>
    public static string Quote(string value) =>
        Plain().IsMatch(value) && !value.EndsWith(' ') ? value : $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private enum Expecting { Key, Value, Item }

    /// <summary>The character span of the scalar at the path, walking the parser's events.</summary>
    private static (int Start, int End)? Find(string yaml, IReadOnlyList<string> path)
    {
        var parser = new Parser(new StringReader(yaml));
        var keys = new List<string?>();
        var states = new Stack<Expecting>();
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case MappingStart or SequenceStart:
                    states.Push(parser.Current is MappingStart ? Expecting.Key : Expecting.Item);
                    keys.Add(null);
                    break;
                case MappingEnd or SequenceEnd:
                    states.Pop();
                    keys.RemoveAt(keys.Count - 1);
                    AfterValue(states);
                    break;
                case Scalar scalar when states.TryPeek(out var state) && state == Expecting.Key:
                    keys[^1] = scalar.Value;
                    states.Pop();
                    states.Push(Expecting.Value);
                    break;
                case Scalar scalar when states.TryPeek(out var state) && state == Expecting.Value && keys.SequenceEqual(path):
                    return ((int)scalar.Start.Index, (int)scalar.End.Index);
                case Scalar:
                    AfterValue(states);
                    break;
            }
        }

        return null;
    }

    /// <summary>After a mapping's value, its next scalar is a key again.</summary>
    private static void AfterValue(Stack<Expecting> states)
    {
        if (states.TryPeek(out var state) && state == Expecting.Value)
        {
            states.Pop();
            states.Push(Expecting.Key);
        }
    }
}

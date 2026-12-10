using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Replaces the whole value at a path in a YAML document's text, whether a single value, a mapping or a list, and
/// nothing else, so a source column written as <c>{ header: Surname }</c> can become
/// <c>{ header: Surname, required: false }</c> on its own line. Values written into a flow mapping or list are quoted
/// so that a comma or bracket stays part of the value.
/// </summary>
public static class YamlNodeText
{
    /// <summary>Replaces the value at the path with <paramref name="text"/>, already written as YAML.</summary>
    /// <exception cref="KeyNotFoundException">Nothing is at that path.</exception>
    public static string Replace(string yaml, IReadOnlyList<string> path, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (start, end, block) = Span(yaml, path);
        return string.Concat(yaml.AsSpan(0, start), block ? $": {text}" : text, yaml.AsSpan(end));
    }

    /// <summary>A mapping written in flow style, <c>{ key: value, ... }</c>, of values already written as YAML.</summary>
    public static string FlowMapping(IEnumerable<(string Key, string Yaml)> entries) =>
        $"{{ {string.Join(", ", entries.Select(e => $"{Quote(e.Key)}: {e.Yaml}"))} }}";

    /// <summary>A list of text values written in flow style, <c>[a, b]</c>.</summary>
    public static string FlowList(IEnumerable<string> values) => $"[{string.Join(", ", values.Select(Quote))}]";

    /// <summary>A value as YAML inside a flow mapping or list: plain when safely plain there, otherwise double-quoted.</summary>
    public static string Quote(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var quoted = YamlText.Quote(value);
        return quoted.StartsWith('"') || !value.Contains(',', StringComparison.Ordinal) ? quoted : $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
    }

    private sealed class Level(bool map)
    {
        public bool Map { get; } = map;

        public bool ExpectKey { get; set; } = map;

        public string? Key { get; set; }

        /// <summary>Where the key ends, just before its colon.</summary>
        public int KeyEnd { get; set; }
    }

    /// <summary>A value being read: where it starts, how deep it is, and whether it is written as a block under its key.</summary>
    private sealed record Open(int Start, int Depth, bool Block);

    /// <summary>
    /// Where the value at the path starts and ends, found by walking the parser's events. A mapping or list written as a
    /// block under its key is replaced from the end of its key to its last character, so the new value is written on
    /// the key's line.
    /// </summary>
    private static (int Start, int End, bool Block) Span(string yaml, IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(path);
        var parser = new Parser(new StringReader(yaml));
        var levels = new List<Level>();
        Open? open = null;
        while (parser.MoveNext())
        {
            var current = parser.Current!;
            if (TookKey(current, levels))
            {
                continue;
            }

            if (open is null && At(levels, path))
            {
                if (current is Scalar)
                {
                    return ((int)current.Start.Index, (int)current.End.Index, false);
                }

                open = Opening(current, levels);
            }

            if (Closed(current, levels) && open is not null && levels.Count == open.Depth)
            {
                return (open.Start, End(yaml, open, (int)current.Start.Index), open.Block);
            }
        }

        throw new KeyNotFoundException($"The document has no value at {string.Join(" / ", path)}.");
    }

    /// <summary>Takes a scalar as the key a mapping is waiting for.</summary>
    private static bool TookKey(ParsingEvent current, List<Level> levels)
    {
        if (current is not Scalar key || !WaitingForKey(levels))
        {
            return false;
        }

        (levels[^1].Key, levels[^1].KeyEnd, levels[^1].ExpectKey) = (key.Value, (int)key.End.Index, false);
        return true;
    }

    private static bool WaitingForKey(List<Level> levels) => levels.Count > 0 && levels[^1].ExpectKey;

    /// <summary>A mapping or list starting as the value: a block one is replaced from the end of its key.</summary>
    private static Open? Opening(ParsingEvent current, List<Level> levels) => current switch
    {
        MappingStart { Style: MappingStyle.Block } or SequenceStart { Style: SequenceStyle.Block } => new Open(levels[^1].KeyEnd, levels.Count, true),
        MappingStart or SequenceStart => new Open((int)current.Start.Index, levels.Count, false),
        _ => null,
    };

    /// <summary>Follows the levels past an event; true when it closed a mapping or list.</summary>
    private static bool Closed(ParsingEvent current, List<Level> levels)
    {
        switch (current)
        {
            case MappingStart or SequenceStart:
                levels.Add(new Level(current is MappingStart));
                return false;
            case MappingEnd or SequenceEnd:
                levels.RemoveAt(levels.Count - 1);
                AfterValue(levels);
                return true;
            default:
                AfterValue(levels);
                return false;
        }
    }

    private static void AfterValue(List<Level> levels)
    {
        if (levels.Count > 0 && levels[^1].Map)
        {
            levels[^1].ExpectKey = true;
        }
    }

    /// <summary>A flow value ends after its closing bracket; a block value at its last character before the next key.</summary>
    private static int End(string yaml, Open open, int closing) =>
        open.Block ? yaml.AsSpan(0, closing).TrimEnd().Length : closing + 1;

    /// <summary>At the path: every level is a mapping waiting for the value of the key the path names there.</summary>
    private static bool At(List<Level> levels, IReadOnlyList<string> path) =>
        levels.Count == path.Count && levels.Count > 0 && levels.Select((level, i) => Holds(level, path[i])).All(match => match);

    /// <summary>A mapping level waiting for the value of this key.</summary>
    private static bool Holds(Level level, string key) => level.Map && !level.ExpectKey && level.Key == key;
}

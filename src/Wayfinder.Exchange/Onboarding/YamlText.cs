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
    [GeneratedRegex(@"^[A-Za-z_(][A-Za-z0-9_ (),.+*/<>=!@-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    /// <summary>One key with a single value: where its key starts, where its value is, and whether its mapping is written in flow style.</summary>
    private sealed record Entry(IReadOnlyList<string> Path, int KeyStart, int ValueStart, int ValueEnd, bool Flow);

    /// <exception cref="KeyNotFoundException">No single value has that path.</exception>
    public static string ReplaceValue(string yaml, IReadOnlyList<string> path, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var entry = Single(yaml, path);
        return string.Concat(yaml.AsSpan(0, entry.ValueStart), Quote(value), yaml.AsSpan(entry.ValueEnd));
    }

    /// <summary>Removes the key at the path and its value, with the whole line it is on.</summary>
    /// <exception cref="KeyNotFoundException">No single value has that path.</exception>
    /// <exception cref="InvalidOperationException">The key is in a mapping written in flow style.</exception>
    public static string RemoveValue(string yaml, IReadOnlyList<string> path)
    {
        var entry = Block(Single(yaml, path));
        var start = LineStart(yaml, entry.KeyStart);
        var end = yaml.IndexOf('\n', entry.ValueEnd);
        return string.Concat(yaml.AsSpan(0, start), end < 0 ? "" : yaml.AsSpan(end + 1));
    }

    /// <summary>Adds a key and value to the mapping at the path, on a new line after its last key, indented the same.</summary>
    /// <exception cref="KeyNotFoundException">The path is not a mapping with at least one key holding a single value.</exception>
    /// <exception cref="InvalidOperationException">The mapping is written in flow style, or already has the key.</exception>
    public static string AddValue(string yaml, IReadOnlyList<string> mappingPath, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(mappingPath);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        var siblings = Entries(yaml).Where(e => e.Path.Count == mappingPath.Count + 1 && e.Path.Take(mappingPath.Count).SequenceEqual(mappingPath)).ToList();
        if (siblings.Count == 0)
        {
            throw new KeyNotFoundException($"The document has no mapping of values at {string.Join(" / ", mappingPath)}.");
        }

        if (siblings.Exists(e => e.Path[^1] == key))
        {
            throw new InvalidOperationException($"{string.Join(" / ", mappingPath)} already has '{key}'.");
        }

        var last = Block(siblings[^1]);
        var indent = yaml[LineStart(yaml, last.KeyStart)..last.KeyStart];
        var end = yaml.IndexOf('\n', last.ValueEnd);
        var at = end < 0 ? yaml.Length : end;
        return string.Concat(yaml.AsSpan(0, at), $"\n{indent}{Quote(key)}: {Quote(value)}", yaml.AsSpan(at));
    }

    /// <summary>A whole or decimal number, such as a club id of 42: read as text into the files' models, so it stays plain.</summary>
    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>A day as the workspace's files write it, such as an override's <c>on: 2026-11-30</c>; read as text, so it stays plain.</summary>
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDate();

    /// <summary>Plain words YAML reads as something other than text: kept as text by quoting them.</summary>
    private static readonly HashSet<string> Reserved = new(["null", "Null", "NULL", "true", "True", "TRUE", "false", "False", "FALSE", "yes", "Yes", "YES", "no", "No", "NO", "on", "On", "ON", "off", "Off", "OFF"], StringComparer.Ordinal);

    /// <summary>A value as YAML: plain when it is safely plain, otherwise double-quoted.</summary>
    public static string Quote(string value) => IsoDate().IsMatch(value) || Number().IsMatch(value) || SafeWords(value) ? value : DoubleQuoted(value);

    /// <summary>Words YAML reads back as the same text: only plain characters, no trailing space, and not a reserved word.</summary>
    private static bool SafeWords(string value) => Plain().IsMatch(value) && !value.EndsWith(' ') && !Reserved.Contains(value);

    /// <summary>A value double-quoted, with its backslashes and quotes escaped.</summary>
    internal static string DoubleQuoted(string value) =>
        $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private static Entry Single(string yaml, IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(path);
        return Entries(yaml).FirstOrDefault(e => e.Path.SequenceEqual(path))
            ?? throw new KeyNotFoundException($"The document has no value at {string.Join(" / ", path)}.");
    }

    private static Entry Block(Entry entry) => entry.Flow
        ? throw new InvalidOperationException($"{string.Join(" / ", entry.Path)} is in a mapping written in flow style ({{ ... }}); change it in the file.")
        : entry;

    private static int LineStart(string yaml, int index) => yaml.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;

    private enum Expecting { Key, Value, Item }

    private sealed record Level(Expecting State, string? Key, int KeyStart, bool Flow);

    /// <summary>Every key holding a single value, in document order, found by walking the parser's events.</summary>
    private static List<Entry> Entries(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        var levels = new List<Level>();
        var entries = new List<Entry>();
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case MappingStart start:
                    levels.Add(new Level(Expecting.Key, null, 0, start.Style == YamlDotNet.Core.Events.MappingStyle.Flow));
                    break;
                case SequenceStart:
                    levels.Add(new Level(Expecting.Item, null, 0, false));
                    break;
                case MappingEnd or SequenceEnd:
                    levels.RemoveAt(levels.Count - 1);
                    AfterValue(levels);
                    break;
                case Scalar scalar when levels.Count > 0 && levels[^1].State == Expecting.Key:
                    levels[^1] = levels[^1] with { State = Expecting.Value, Key = scalar.Value, KeyStart = (int)scalar.Start.Index };
                    break;
                case Scalar scalar:
                    if (levels.Count > 0 && levels[^1].State == Expecting.Value && levels.All(l => l.Key is not null))
                    {
                        entries.Add(new Entry([.. levels.Select(l => l.Key!)], levels[^1].KeyStart, (int)scalar.Start.Index, (int)scalar.End.Index, levels[^1].Flow));
                    }

                    AfterValue(levels);
                    break;
            }
        }

        return entries;
    }

    /// <summary>After a mapping's value, its next scalar is a key again.</summary>
    private static void AfterValue(List<Level> levels)
    {
        if (levels.Count > 0 && levels[^1].State == Expecting.Value)
        {
            levels[^1] = levels[^1] with { State = Expecting.Key };
        }
    }
}

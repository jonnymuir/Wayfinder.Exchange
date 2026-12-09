using System.Text.RegularExpressions;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A key of an item to add: with a single value, or with keys of its own, written as a nested block.</summary>
public sealed record YamlField(string Key, string? Value, IReadOnlyList<YamlField>? Children = null);

/// <summary>Adds an item to a top-level list in a YAML document's text, leaving everything else exactly as it was.</summary>
public static partial class YamlList
{
    /// <summary>
    /// Adds an item, a mapping of the given keys and values, to the end of the top-level list at <paramref name="key"/>,
    /// indented as its items are. A document without the list, or with an empty one (<c>[]</c>), gains it at the end.
    /// Everything else in the text is left exactly as it was.
    /// </summary>
    /// <exception cref="InvalidOperationException">The list is written in flow style with items in it.</exception>
    public static string AppendItem(string yaml, string key, IReadOnlyList<(string Key, string Value)> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return AppendItem(yaml, key, [.. fields.Select(f => new YamlField(f.Key, f.Value))]);
    }

    /// <summary>Adds an item whose keys may hold keys of their own, written as nested blocks.</summary>
    /// <exception cref="InvalidOperationException">The list is written in flow style with items in it.</exception>
    public static string AppendItem(string yaml, string key, IReadOnlyList<YamlField> fields)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(fields);
        var lines = yaml.Split('\n').ToList();
        var at = lines.FindIndex(line => TopLevelKey(line) == key);
        if (at < 0)
        {
            return $"{yaml.TrimEnd('\n')}\n{key}:\n{Item("  ", fields)}";
        }

        var rest = lines[at][(key.Length + 1)..].Trim();
        if (rest.StartsWith('[') && !rest.StartsWith("[]", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{key} is written in flow style ([ ... ]); change it in the file.");
        }

        var end = lines.FindIndex(at + 1, line => TopLevelKey(line) is not null);
        end = end < 0 ? lines.Count : end;
        var last = Enumerable.Range(at, end - at).Last(i => lines[i].Trim().Length > 0);
        var indent = lines.Skip(at + 1).Take(end - at - 1).Select(l => ItemIndent().Match(l)).FirstOrDefault(m => m.Success)?.Groups[1].Value ?? "  ";
        lines[at] = rest.StartsWith("[]", StringComparison.Ordinal) ? $"{key}:" : lines[at];
        lines.Insert(last + 1, Item(indent, fields).TrimEnd('\n'));
        return string.Join('\n', lines);
    }

    [GeneratedRegex(@"^(\s*)- ", RegexOptions.CultureInvariant)]
    private static partial Regex ItemIndent();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*):(\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex TopLevel();

    private static string? TopLevelKey(string line) => TopLevel().Match(line) is { Success: true } match ? match.Groups[1].Value : null;

    private static string Item(string indent, IReadOnlyList<YamlField> fields) =>
        string.Concat(fields.Select((field, i) => Field($"{indent}{(i == 0 ? "- " : "  ")}", $"{indent}    ", field)));

    /// <summary>One key at its indent: its value on the same line, or its own keys on the lines below, indented further.</summary>
    private static string Field(string prefix, string childIndent, YamlField field) => field.Children is { } children
        ? $"{prefix}{field.Key}:\n{string.Concat(children.Select(child => Field(childIndent, $"{childIndent}  ", child)))}"
        : $"{prefix}{field.Key}: {YamlText.Quote(field.Value ?? "")}\n";}

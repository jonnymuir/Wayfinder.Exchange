using System.Globalization;
using System.Text.Json.Nodes;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>An input that differs between two runs: a file's key, version and hash, or an extract file's hash.</summary>
public sealed record InputChange(string Name, string? Before, string? After);

/// <summary>A count that differs between two runs.</summary>
public sealed record CountChange(string Name, decimal Before, decimal After);

/// <summary>A check whose outcome differs between two runs.</summary>
public sealed record CheckChange(string Name, string? Before, string? After);

/// <summary>One value of a row that differs.</summary>
public sealed record ValueChange(string Column, string? Before, string? After);

/// <summary>A target row that differs: added, removed, or changed in status or values, with the source row it comes from.</summary>
public sealed record RowChange(string Table, string Key, string? SourceRow, string Change, IReadOnlyList<ValueChange> Values);

/// <summary>
/// What moved between two runs of an onboarding, read from each run's <c>run.json</c> and <c>result.json</c>:
/// the inputs that changed, each table's counts, issues by code, every check, and the target rows that were
/// added, removed, or changed in status or value, matched by table and key. Only differences are listed.
/// </summary>
public sealed record RunComparison(
    IReadOnlyList<InputChange> Inputs,
    IReadOnlyList<CountChange> Counts,
    IReadOnlyList<CheckChange> Checks,
    IReadOnlyList<RowChange> Rows,
    int RowsNotListed)
{
    public const int MaxRows = 200;

    private static readonly string[] UsedFiles = ["onboarding", "mapping", "source"];

    public string ToJson() => OnboardingResult.Json(this);

    public static RunComparison Compare(string runBefore, string resultBefore, string runAfter, string resultAfter)
    {
        ArgumentNullException.ThrowIfNull(resultBefore);
        ArgumentNullException.ThrowIfNull(resultAfter);
        using var before = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(resultBefore));
        using var after = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(resultAfter));
        return Compare(runBefore, before, runAfter, after);
    }

    /// <summary>Compares two runs whose results are read a row at a time, so results of any size can be compared.</summary>
    public static RunComparison Compare(string runBefore, Stream resultBefore, string runAfter, Stream resultAfter)
    {
        var (before, after) = (JsonNode.Parse(runBefore)!, JsonNode.Parse(runAfter)!);
        var (rows, total) = RunRows.Compare(resultBefore, resultAfter, MaxRows);
        return new RunComparison(InputChanges(before, after), CountChanges(before, after), CheckChanges(before, after), rows, total - rows.Count);
    }

    /// <summary>
    /// How a run's inputs differ from an approved run's, by full hash: the Exchange version, the onboarding, mapping
    /// and source profile, and each extract file. None when the run read exactly what was approved.
    /// </summary>
    public static IReadOnlyList<InputChange> InputsDiffer(string approvedRun, string run)
    {
        var (approved, actual) = (JsonNode.Parse(approvedRun)!, JsonNode.Parse(run)!);
        static string? Text(JsonNode? node) => node?.GetValue<string>();
        var changes = new List<InputChange> { new("exchange", Text(approved["exchange"]), Text(actual["exchange"])) };
        changes.AddRange(UsedFiles.Select(name => new InputChange(name, Text(approved[name]?["hash"]), Text(actual[name]?["hash"]))));
        changes.AddRange(Pairs(approved["files"], actual["files"]).Select(pair => new InputChange($"extract {pair.Key}", pair.Before, pair.After)));
        return [.. changes.Where(change => change.Before != change.After)];
    }

    private static List<InputChange> InputChanges(JsonNode before, JsonNode after)
    {
        static string? Used(JsonNode? file) => file is null ? null : $"{file["key"]} v{file["version"]} ({file["hash"]!.GetValue<string>()[..12]})";
        var changes = new List<InputChange> { new("exchange", before["exchange"]?.GetValue<string>(), after["exchange"]?.GetValue<string>()) };
        changes.AddRange(UsedFiles.Select(name => new InputChange(name, Used(before[name]), Used(after[name]))));
        changes.AddRange(Pairs(before["files"], after["files"]).Select(pair => new InputChange($"extract {pair.Key}", pair.Before, pair.After)));
        return [.. changes.Where(change => change.Before != change.After)];
    }

    private static List<CountChange> CountChanges(JsonNode before, JsonNode after)
    {
        var counts = new List<CountChange>();
        foreach (var (table, b, a) in Join(before["targets"], after["targets"], "table"))
        {
            counts.Add(new CountChange($"{table} would load", Number(b?["wouldLoad"]), Number(a?["wouldLoad"])));
        }

        counts.AddRange(Pairs(before["issuesByCode"], after["issuesByCode"]).Select(pair => new CountChange($"issue {pair.Key}", Number(pair.Before), Number(pair.After))));
        return [.. counts.Where(count => count.Before != count.After)];
    }

    private static List<CheckChange> CheckChanges(JsonNode before, JsonNode after)
    {
        static string? Control(JsonNode? c) => c is null ? null : $"{c["actual"]}{(c["reconciled"]!.GetValue<bool>() ? ", reconciled" : $", off by {c["difference"]}")}";
        static string? Reconcile(JsonNode? r) => r is null ? null : r["reconciled"]!.GetValue<bool>() ? "reconciled"
            : string.Join(", ", r["groups"]!.AsArray().Where(g => Number(g!["difference"]) != 0).Select(g => $"{g!["group"]} off by {g["difference"]}"));
        static string? Example(JsonNode? e) => e is null ? null : e["passed"]!.GetValue<bool>() ? "holds" : "does not hold";
        var changes = Join(before["checks"]?["controls"], after["checks"]?["controls"], "name").Select(j => new CheckChange($"control {j.Key}", Control(j.Before), Control(j.After)))
            .Concat(Join(before["checks"]?["reconciliations"], after["checks"]?["reconciliations"], "name").Select(j => new CheckChange($"reconcile {j.Key}", Reconcile(j.Before), Reconcile(j.After))))
            .Concat(Join(before["checks"]?["examples"], after["checks"]?["examples"], "name").Select(j => new CheckChange($"example {j.Key}", Example(j.Before), Example(j.After))));
        return [.. changes.Where(change => change.Before != change.After)];
    }

    /// <summary>The entries of two JSON objects, by name, with each side's value as text.</summary>
    internal static IEnumerable<(string Key, string? Before, string? After)> Pairs(JsonNode? before, JsonNode? after)
    {
        var b = before?.AsObject() ?? [];
        var a = after?.AsObject() ?? [];
        return b.Select(p => p.Key).Union(a.Select(p => p.Key), StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(key => (key, Text(b[key]), Text(a[key])));
    }

    /// <summary>The items of two JSON arrays, matched by a property.</summary>
    internal static IEnumerable<(string Key, JsonNode? Before, JsonNode? After)> Join(JsonNode? before, JsonNode? after, string by)
    {
        var b = (before?.AsArray() ?? []).OfType<JsonNode>().ToDictionary(n => Text(n[by])!, StringComparer.Ordinal);
        var a = (after?.AsArray() ?? []).OfType<JsonNode>().ToDictionary(n => Text(n[by])!, StringComparer.Ordinal);
        return b.Keys.Union(a.Keys, StringComparer.Ordinal).Select(key => (key, b.GetValueOrDefault(key), a.GetValueOrDefault(key)));
    }

    internal static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => node.ToJsonString(),
    };

    private static decimal Number(JsonNode? node) => node is null ? 0 : decimal.Parse(node.ToJsonString(), NumberStyles.Number, CultureInfo.InvariantCulture);

    private static decimal Number(string? text) => text is null ? 0 : decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
}

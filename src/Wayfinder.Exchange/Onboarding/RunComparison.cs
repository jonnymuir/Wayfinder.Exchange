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
        var (before, after) = (JsonNode.Parse(runBefore)!, JsonNode.Parse(runAfter)!);
        var rows = RunRows.Compare(JsonNode.Parse(resultBefore)!, JsonNode.Parse(resultAfter)!);
        return new RunComparison(InputChanges(before, after), CountChanges(before, after), CheckChanges(before, after), [.. rows.Take(MaxRows)], Math.Max(0, rows.Count - MaxRows));
    }

    private static List<InputChange> InputChanges(JsonNode before, JsonNode after)
    {
        static string? Used(JsonNode? file) => file is null ? null : $"{file["key"]} v{file["version"]} ({file["hash"]!.GetValue<string>()[..12]})";
        var changes = UsedFiles.Select(name => new InputChange(name, Used(before[name]), Used(after[name]))).ToList();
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

/// <summary>Target rows matched by table and key across two results.</summary>
internal static class RunRows
{
    public static List<RowChange> Compare(JsonNode before, JsonNode after)
    {
        var changes = new List<RowChange>();
        foreach (var (table, b, a) in RunComparison.Join(before["targets"], after["targets"], "table"))
        {
            foreach (var (key, rowBefore, rowAfter) in RunComparison.Join(b?["rows"], a?["rows"], "key"))
            {
                if (Change(table, key, rowBefore, rowAfter) is { } change)
                {
                    changes.Add(change);
                }
            }
        }

        return changes;
    }

    private static RowChange? Change(string table, string key, JsonNode? before, JsonNode? after)
    {
        var sourceRow = RunComparison.Text((after ?? before)!["sourceRow"]);
        if (before is null || after is null)
        {
            return new RowChange(table, key, sourceRow, before is null ? $"added ({RunComparison.Text(after!["status"])})" : $"removed (was {RunComparison.Text(before["status"])})", []);
        }

        var values = RunComparison.Pairs(before["values"], after["values"]).Where(p => p.Before != p.After).Select(p => new ValueChange(p.Key, p.Before, p.After)).ToList();
        var (statusBefore, statusAfter) = (RunComparison.Text(before["status"]), RunComparison.Text(after["status"]));
        return statusBefore == statusAfter && values.Count == 0 ? null
            : new RowChange(table, key, sourceRow, statusBefore == statusAfter ? "changed" : $"{statusBefore} to {statusAfter}", values);
    }
}

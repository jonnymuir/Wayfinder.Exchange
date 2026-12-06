using System.Globalization;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Runtime;

/// <summary>A row being simulated, with where it sits among the batch's aggregates.</summary>
internal sealed class WorkingRow(string recordSet, string rowKey)
{
    public string RecordSet { get; } = recordSet;

    public string RowKey { get; } = rowKey;

    public string? AggregateKey { get; set; }

    public EvaluatedRow Row { get; set; } = null!;

    public bool HasError => Row.Issues.Any(issue => issue.Severity == IssueSeverity.Error);
}

/// <summary>
/// Links rows across record sets. Each record set with a <c>rowKey</c> is indexed by its business
/// key once evaluated, so that its children (always declared after it) can find their parent. A
/// root row is its own aggregate; a child joins its parent's. A row in an aggregate with any error
/// is held, so an aggregate commits whole or not at all.
/// </summary>
internal sealed class AggregateLinker
{
    private readonly Dictionary<string, Dictionary<string, List<WorkingRow>>> _indexes = new(StringComparer.Ordinal);

    /// <summary>Indexes a finished record set by its business key, flagging blank and duplicate keys.</summary>
    public void Index(RecordSetDefinition recordSet, IReadOnlyList<WorkingRow> rows)
    {
        if (recordSet.RowKey is null)
        {
            return;
        }

        var rowKey = recordSet.RowKey;
        var index = KeyedRows(rows, rowKey)
            .GroupBy(keyed => keyed.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(keyed => keyed.Row).ToList(), StringComparer.Ordinal);
        foreach (var duplicates in index.Values.Where(matches => matches.Count > 1))
        {
            FlagDuplicates(duplicates, rowKey);
        }

        _indexes[recordSet.Key] = index;
    }

    /// <summary>
    /// Finds a child row's parent from its link column, sets its aggregate, and returns the parent's
    /// scope for its expressions. A missing or ambiguous parent is an error on the child.
    /// </summary>
    public IReadOnlyDictionary<string, object?>? ResolveParent(
        RecordSetDefinition recordSet,
        WorkingRow child,
        IReadOnlyDictionary<string, object?> childValues,
        List<SimulationIssue> issues)
    {
        if (recordSet.Parent is null)
        {
            child.AggregateKey = child.RowKey;
            return null;
        }

        var link = recordSet.Parent;
        var key = KeyText(childValues[link.On]);
        var matches = key is null ? null : _indexes[link.RecordSet].GetValueOrDefault(key);
        if (matches is null)
        {
            issues.Add(new SimulationIssue("ORPHAN_ROW", IssueSeverity.Error, $"No {link.RecordSet} row has {link.On} '{key}'.", link.On));
            return null;
        }

        if (matches.Count > 1)
        {
            issues.Add(new SimulationIssue("AMBIGUOUS_PARENT", IssueSeverity.Error, $"More than one {link.RecordSet} row has {link.On} '{key}'.", link.On));
            return null;
        }

        child.AggregateKey = matches[0].AggregateKey;
        return matches[0].Row.Scope;
    }

    /// <summary>Holds every aggregate with an error, and names on its root what is holding it.</summary>
    public static IReadOnlySet<string> HoldAggregates(IReadOnlyList<WorkingRow> rows)
    {
        var held = rows.Where(r => r.HasError && r.AggregateKey is not null).Select(r => r.AggregateKey!).ToHashSet(StringComparer.Ordinal);
        foreach (var root in rows.Where(r => r.RowKey == r.AggregateKey && held.Contains(r.RowKey)))
        {
            var failing = rows
                .Where(r => r.AggregateKey == root.RowKey && r.HasError && r != root)
                .GroupBy(r => r.RecordSet, StringComparer.Ordinal)
                .Select(g => $"{g.Count().ToString(CultureInfo.InvariantCulture)} {g.Key}")
                .ToList();
            if (failing.Count > 0)
            {
                root.Row.Issues.Add(new SimulationIssue(
                    "AGGREGATE_HELD",
                    IssueSeverity.Warning,
                    $"Held until these rows are fixed: {string.Join(", ", failing)}."));
            }
        }

        return held;
    }

    /// <summary>Each row with its business key as text. A row with a blank key gets an error and is left out.</summary>
    private static List<(string Key, WorkingRow Row)> KeyedRows(IReadOnlyList<WorkingRow> rows, string rowKey)
    {
        var keyed = new List<(string Key, WorkingRow Row)>();
        foreach (var row in rows)
        {
            var key = KeyText(row.Row.Values[rowKey]);
            if (key is null)
            {
                row.Row.Issues.Add(new SimulationIssue("ROW_KEY_MISSING", IssueSeverity.Error, $"The row has no {rowKey}, which identifies it.", rowKey));
                continue;
            }

            keyed.Add((key, row));
        }

        return keyed;
    }

    private static void FlagDuplicates(List<WorkingRow> duplicates, string rowKey)
    {
        var others = string.Join(", ", duplicates.Select(d => d.RowKey));
        foreach (var row in duplicates)
        {
            row.Row.Issues.Add(new SimulationIssue("DUPLICATE_KEY", IssueSeverity.Error, $"{rowKey} is shared by rows {others}.", rowKey));
        }
    }

    private static string? KeyText(object? value) => value switch
    {
        null => null,
        decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}

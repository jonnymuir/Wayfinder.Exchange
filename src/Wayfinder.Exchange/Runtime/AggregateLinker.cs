using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Links rows across record sets as they are read. A root row is its own aggregate; a child joins its
/// parent's. Only a record set that others belong to is indexed by its business key, holding for each key
/// what a child needs from its parent, so its children (always declared after it) can find it; a key shared
/// by more than one row is ambiguous. Every keyed record set's keys go to a <see cref="DuplicateKeys"/>, so
/// the rows sharing a key are found however many rows there are.
/// </summary>
internal sealed class AggregateLinker(IReadOnlyList<RecordSetDefinition> recordSets, SpillFolder? folder)
{
    /// <summary>What a child needs from its parent: the aggregate, and the parent's scope for its expressions. A key held by more than one row is ambiguous.</summary>
    private sealed record Parent(string? AggregateKey, IReadOnlyDictionary<string, object?> Scope)
    {
        public bool Ambiguous { get; set; }
    }

    private readonly HashSet<string> _parents = recordSets.Select(set => set.Parent?.RecordSet).OfType<string>().ToHashSet(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, Parent>> _indexes = new(StringComparer.Ordinal);
    private DuplicateKeys? _keys;

    /// <summary>Starts a record set: its keys are collected, and indexed if other record sets belong to it.</summary>
    public void Begin(RecordSetDefinition recordSet)
    {
        _keys = recordSet.RowKey is null ? null : new DuplicateKeys(folder);
        if (_parents.Contains(recordSet.Key))
        {
            _indexes[recordSet.Key] = new Dictionary<string, Parent>(StringComparer.Ordinal);
        }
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
        var key = BusinessKey.Text(childValues[link.On]);
        var parent = key is null ? null : _indexes[link.RecordSet].GetValueOrDefault(key);
        if (parent is null)
        {
            issues.Add(child.ErrorAt(link.On, "ORPHAN_ROW", $"No {link.RecordSet} row has {link.On} '{key}'."));
            return null;
        }

        if (parent.Ambiguous)
        {
            issues.Add(child.ErrorAt(link.On, "AMBIGUOUS_PARENT", $"More than one {link.RecordSet} row has {link.On} '{key}'."));
            return null;
        }

        child.AggregateKey = parent.AggregateKey;
        return parent.Scope;
    }

    /// <summary>
    /// Keys an evaluated row: a blank key is an error on it; otherwise the key is collected, and indexed when
    /// other record sets belong to this one.
    /// </summary>
    public void Key(RecordSetDefinition recordSet, WorkingRow row)
    {
        if (recordSet.RowKey is not { } rowKey)
        {
            return;
        }

        var key = BusinessKey.Text(row.Row.Values[rowKey]);
        if (key is null)
        {
            row.Row.Issues.Add(row.ErrorAt(rowKey, "ROW_KEY_MISSING", $"The row has no {rowKey}, which identifies it."));
            return;
        }

        _keys!.Add(key, new KeyedRow(row.RowKey, row.RowNumber, row.RawAt(rowKey)));
        if (_indexes.TryGetValue(recordSet.Key, out var index) && !index.TryAdd(key, new Parent(row.AggregateKey, row.Row.Scope)))
        {
            index[key].Ambiguous = true;
        }
    }

    /// <summary>Once a record set is read: the issue on each row whose key another row shares, at its key cell, by row key.</summary>
    public Dictionary<string, SimulationIssue> Duplicates(RecordSetDefinition recordSet, RecordSetLayout layout)
    {
        var issues = new Dictionary<string, SimulationIssue>(StringComparer.Ordinal);
        foreach (var group in _keys?.Groups() ?? [])
        {
            var shared = string.Join(", ", group.Select(row => row.RowKey));
            foreach (var row in group)
            {
                issues[row.RowKey] = new SimulationIssue(
                    "DUPLICATE_KEY", IssueSeverity.Error, $"{recordSet.RowKey} is shared by rows {shared}.",
                    recordSet.RowKey, CellReference.Of(layout.SheetName, row.RowNumber, layout.ColumnIndex(recordSet.RowKey!)), row.Raw);
            }
        }

        return issues;
    }
}

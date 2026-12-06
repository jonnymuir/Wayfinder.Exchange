using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Targets;

/// <summary>A row the in-memory target holds, with the lineage of the commit that wrote it.</summary>
public sealed record TargetRecord(
    string RecordSet,
    string Key,
    IReadOnlyDictionary<string, object?> Values,
    string SourceRow,
    IReadOnlyList<SourceCorrection> Corrections,
    BatchLineage Lineage);

/// <summary>
/// A target that keeps rows in memory: the mock a reference app and tests commit to before a real
/// database exists. A keyed record is inserted or updated by its key. A parent's children
/// (<c>M000001/1</c>, <c>M000001/2</c>) are replaced as a set, so a child missing from a later file
/// is removed.
/// </summary>
public sealed class InMemoryExchangeTarget : IExchangeTarget
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string RecordSet, string Key), TargetRecord> _records = [];

    /// <summary>Every record held, in record set and key order.</summary>
    public IReadOnlyList<TargetRecord> Records
    {
        get
        {
            lock (_gate)
            {
                return [.. _records.Values.OrderBy(r => r.RecordSet, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal)];
            }
        }
    }

    public TargetDiff Diff(CommitPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        lock (_gate)
        {
            return DiffLocked(plan);
        }
    }

    public CommitReceipt Commit(CommitPlan plan, BatchLineage lineage)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(lineage);
        lock (_gate)
        {
            var diff = DiffLocked(plan);
            foreach (var stale in StaleChildren(plan))
            {
                _records.Remove(stale);
            }

            foreach (var record in plan.Records)
            {
                _records[(record.RecordSet, record.Key)] = new TargetRecord(
                    record.RecordSet, record.Key, record.Values, record.SourceRow, record.Corrections, lineage);
            }

            return new CommitReceipt(lineage.BatchId, plan.Records.Count, plan.HeldAggregates, diff);
        }
    }

    private TargetDiff DiffLocked(CommitPlan plan)
    {
        var stale = StaleChildren(plan).ToLookup(key => key.RecordSet, StringComparer.Ordinal);
        var sets = plan.Records.Select(r => r.RecordSet).Concat(stale.Select(g => g.Key)).Distinct(StringComparer.Ordinal);
        return new TargetDiff([.. sets.Select(set => Count(set, plan.Records.Where(r => r.RecordSet == set), stale[set].Count()))]);
    }

    private RecordSetDiff Count(string set, IEnumerable<PlannedRecord> records, int deletes)
    {
        int inserts = 0, updates = 0, unchanged = 0;
        foreach (var record in records)
        {
            if (!_records.TryGetValue((set, record.Key), out var held))
            {
                inserts++;
            }
            else if (SameValues(held.Values, record.Values))
            {
                unchanged++;
            }
            else
            {
                updates++;
            }
        }

        return new RecordSetDiff(set, inserts, updates, unchanged, deletes);
    }

    /// <summary>Children held for a parent this plan writes, that the plan no longer has.</summary>
    private List<(string RecordSet, string Key)> StaleChildren(CommitPlan plan)
    {
        var planned = plan.Records.Select(r => (r.RecordSet, r.Key)).ToHashSet();
        var parents = plan.Records.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        return _records.Keys
            .Where(key => !planned.Contains(key) && ParentOf(key.Key) is { } parent && parents.Contains(parent))
            .ToList();
    }

    private static string? ParentOf(string key)
    {
        var slash = key.LastIndexOf('/');
        return slash > 0 ? key[..slash] : null;
    }

    private static bool SameValues(IReadOnlyDictionary<string, object?> left, IReadOnlyDictionary<string, object?> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && Equals(pair.Value, value));
}

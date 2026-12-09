using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Targets;

/// <summary>
/// One record a load would write: its table, its key there, its values, the source row it came from and the
/// overrides applied to that row.
/// </summary>
public sealed record PlannedRecord(
    string RecordSet,
    string Key,
    IReadOnlyDictionary<string, object?> Values,
    string SourceRow,
    IReadOnlyList<SourceCorrection> Corrections);

/// <summary>
/// What a load of a run would write: every row of every aggregate that can load, table by table in write
/// order, and nothing from a held aggregate, an orphan or a rejected batch.
/// </summary>
public sealed record CommitPlan(IReadOnlyList<PlannedRecord> Records, int HeldAggregates)
{
    /// <summary>The same records as a plan read record set by record set, in the order each record set first appears.</summary>
    public PlanRecords Stream()
    {
        var sets = Records.Select(r => r.RecordSet).Distinct(StringComparer.Ordinal).ToList();
        return new PlanRecords(sets, set => Records.Where(r => r.RecordSet == set), Records.Count, HeldAggregates);
    }
}

/// <summary>
/// What a commit would write, read record set by record set as it is written rather than held, so a load of
/// any size never holds its records: the record sets in write order, each one's records, how many records in
/// all, and how many aggregates are held.
/// </summary>
public sealed class PlanRecords(IReadOnlyList<string> recordSets, Func<string, IEnumerable<PlannedRecord>> records, int count, int heldAggregates)
{
    public IReadOnlyList<string> RecordSets { get; } = recordSets;

    public int Count { get; } = count;

    public int HeldAggregates { get; } = heldAggregates;

    /// <summary>One record set's records, in order, read as they are enumerated.</summary>
    public IEnumerable<PlannedRecord> Of(string recordSet) => records(recordSet);

    /// <summary>Every record, record set by record set.</summary>
    public IEnumerable<PlannedRecord> All() => RecordSets.SelectMany(Of);
}

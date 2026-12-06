namespace Wayfinder.Exchange.Targets;

/// <summary>Who and what a commit came from: recorded with every row it writes.</summary>
public sealed record BatchLineage(
    string BatchId,
    string BlueprintKey,
    int BlueprintVersion,
    string BlueprintHash,
    string SourceFileHash,
    DateTimeOffset CommittedAt);

/// <summary>What a commit would do, or did, to one record set: rows inserted, updated, left unchanged, and children removed.</summary>
public sealed record RecordSetDiff(string RecordSet, int Inserts, int Updates, int Unchanged, int Deletes);

/// <summary>What a commit would do, or did, to the target, record set by record set.</summary>
public sealed record TargetDiff(IReadOnlyList<RecordSetDiff> RecordSets);

/// <summary>The outcome of a commit: the batch, how many aggregates went in and were held, and what changed.</summary>
public sealed record CommitReceipt(string BatchId, int CommittedRecords, int HeldAggregates, TargetDiff Diff);

/// <summary>
/// Where committed rows go. <see cref="Diff"/> says what a commit would change without writing
/// anything, which is what a simulation shows a person before they commit; <see cref="Commit"/>
/// writes the plan and the lineage with every row. A commit is all or nothing, and committing the
/// same plan twice changes nothing the second time.
/// </summary>
public interface IExchangeTarget
{
    TargetDiff Diff(CommitPlan plan);

    CommitReceipt Commit(CommitPlan plan, BatchLineage lineage);
}

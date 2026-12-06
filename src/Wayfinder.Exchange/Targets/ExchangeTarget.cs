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

/// <summary>
/// A reason the target cannot take a record as it is, such as a foreign key it cannot find. It is the
/// target's answer, not the blueprint's, so a simulation shows it as a batch issue and a commit with any
/// problem writes nothing.
/// </summary>
public sealed record TargetProblem(string RecordSet, string Key, string SourceRow, string Code, string Message)
{
    /// <summary>The problems as one line for a person, empty when there are none.</summary>
    public static string Describe(IEnumerable<TargetProblem> problems) =>
        string.Join(" ", problems.Select(problem => $"{problem.Code} ({problem.RecordSet} {problem.Key}, row {problem.SourceRow}): {problem.Message}"));
}

/// <summary>What a commit would do, or did, to the target, record set by record set, and anything that stops it.</summary>
public sealed record TargetDiff(IReadOnlyList<RecordSetDiff> RecordSets)
{
    public IReadOnlyList<TargetProblem> Problems { get; init; } = [];
}

/// <summary>Thrown by a commit the target refuses. Nothing was written.</summary>
public sealed class TargetRejectedException(IReadOnlyList<TargetProblem> problems)
    : Exception(TargetProblem.Describe(problems))
{
    public IReadOnlyList<TargetProblem> Problems { get; } = problems;
}

/// <summary>The outcome of a commit: the batch, how many aggregates went in and were held, and what changed.</summary>
public sealed record CommitReceipt(string BatchId, int CommittedRecords, int HeldAggregates, TargetDiff Diff);

/// <summary>
/// Where committed rows go. <see cref="Diff"/> says what a commit would change without writing
/// anything, which is what a simulation shows a person before they commit; <see cref="Commit"/>
/// writes the plan and the lineage with every row. A commit is all or nothing: if the diff has any
/// problem it throws <see cref="TargetRejectedException"/> and writes nothing. Committing the same
/// batch twice changes nothing the second time.
/// </summary>
public interface IExchangeTarget
{
    TargetDiff Diff(CommitPlan plan);

    CommitReceipt Commit(CommitPlan plan, BatchLineage lineage);
}

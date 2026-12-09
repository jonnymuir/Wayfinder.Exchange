using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Targets;

/// <summary>Who and what a load came from: recorded with every row it writes.</summary>
public sealed record BatchLineage(string BatchId, UsedFile Mapping, string SourceFileHash, DateTimeOffset CommittedAt)
{
    /// <summary>The run record of the run that loaded, as JSON: the Exchange version, the commit, every input's hash and every check.</summary>
    public string? RunRecord { get; init; }
}

/// <summary>What a load would do, or did, to one table: rows inserted, updated and left unchanged.</summary>
public sealed record RecordSetDiff(string RecordSet, int Inserts, int Updates, int Unchanged);

/// <summary>
/// A reason the database cannot take a record as it is, such as a foreign key it cannot find. It is the
/// database's answer, not the mapping's, and a load with any problem writes nothing.
/// </summary>
public sealed record TargetProblem(string RecordSet, string Key, string SourceRow, string Code, string Message)
{
    /// <summary>The problems as one line for a person, empty when there are none.</summary>
    public static string Describe(IEnumerable<TargetProblem> problems) =>
        string.Join(" ", problems.Select(problem => $"{problem.Code} ({problem.RecordSet} {problem.Key}, row {problem.SourceRow}): {problem.Message}"));
}

/// <summary>What a load would do, or did, to the database, table by table, and anything that stops it.</summary>
public sealed record TargetDiff(IReadOnlyList<RecordSetDiff> RecordSets)
{
    public IReadOnlyList<TargetProblem> Problems { get; init; } = [];
}

/// <summary>Thrown by a load the database refuses. Nothing was written.</summary>
public sealed class TargetRejectedException(IReadOnlyList<TargetProblem> problems)
    : Exception(TargetProblem.Describe(problems))
{
    public IReadOnlyList<TargetProblem> Problems { get; } = problems;
}

/// <summary>The outcome of a load: the batch, how many records went in, how many aggregates were held, and what changed.</summary>
public sealed record CommitReceipt(string BatchId, int CommittedRecords, int HeldAggregates, TargetDiff Diff);

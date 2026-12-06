using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Everything a simulation decided, and why. The same source file and blueprint text always give
/// an identical result, so a result can be stored, diffed and replayed as evidence.
/// </summary>
public sealed record SimulationResult
{
    public required string BlueprintKey { get; init; }

    public required int BlueprintVersion { get; init; }

    /// <summary>SHA-256 of the blueprint text, so a result names exactly which rules produced it.</summary>
    public required string BlueprintHash { get; init; }

    public required string SourceFileHash { get; init; }

    public required BatchStatus Status { get; init; }

    /// <summary>Problems with the file as a whole. Any error here rejects the batch: nothing commits.</summary>
    public required IReadOnlyList<SimulationIssue> BatchIssues { get; init; }

    public required SimulationSummary Summary { get; init; }

    public required IReadOnlyList<RecordSetResult> RecordSets { get; init; }
}

public enum BatchStatus
{
    /// <summary>The file was read and every row decided. Committable aggregates may commit.</summary>
    Completed,

    /// <summary>A batch-level error. Nothing in the batch may commit.</summary>
    Rejected,
}

public enum RowStatus
{
    Clean,

    /// <summary>Passes, with at least one warning a person may want to see.</summary>
    Warning,

    /// <summary>Has at least one error. Its whole aggregate is held.</summary>
    Error,

    /// <summary>No problem of its own, but held because another row in its aggregate has an error.</summary>
    Held,
}

/// <summary>
/// One reason a row or batch needs attention. <see cref="Code"/> is stable and machine-readable;
/// <see cref="Cell"/> points at the exact source cell when there is one.
/// </summary>
public sealed record SimulationIssue(
    string Code,
    IssueSeverity Severity,
    string Message,
    string? Column = null,
    string? Cell = null,
    string? RawValue = null);

public sealed record RecordSetResult(string Key, IReadOnlyList<SimulatedRow> Rows);

/// <summary>
/// One source row after mapping. <see cref="RowKey"/> is its source coordinate (<c>Members!R12</c>),
/// stable across correction rounds. <see cref="AggregateKey"/> is the row key of the root row it
/// commits with, or null for a row with no root (an orphan). <see cref="Corrections"/> lists the
/// people's corrections overlaid on its source cells, or is null when there were none.
/// </summary>
public sealed record SimulatedRow(
    string RowKey,
    int SourceRow,
    RowStatus Status,
    string? AggregateKey,
    IReadOnlyDictionary<string, object?> Values,
    IReadOnlyList<SimulationIssue> Issues,
    IReadOnlyList<SourceCorrection>? Corrections = null);

public sealed record SimulationSummary(
    int TotalRows,
    int CleanRows,
    int WarningRows,
    int ErrorRows,
    int HeldRows,
    int CommittableAggregates,
    int HeldAggregates);

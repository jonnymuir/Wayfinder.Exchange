using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// One row of a target table, as a load would write it: its key, its id when the package decides it,
/// its values, the source row it came from (<c>members!R5</c>) and any corrections to that row, its
/// status and issues. A reference to a table whose ids the database generates holds the referenced
/// row's key, resolved to its id at load.
/// </summary>
public sealed record TargetRow(
    string Table,
    string Key,
    string? Id,
    IReadOnlyDictionary<string, object?> Values,
    string SourceRow,
    string? AggregateKey,
    RowStatus Status,
    IReadOnlyList<SimulationIssue> Issues,
    IReadOnlyList<SourceCorrection> Corrections)
{
    public bool WouldLoad => Status is RowStatus.Clean or RowStatus.Warning;
}

/// <summary>One target table's rows, in source order.</summary>
public sealed record TargetTableResult(string Table, IReadOnlyList<TargetRow> Rows);

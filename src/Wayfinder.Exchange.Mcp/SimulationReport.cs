using Wayfinder.Exchange.Profiling;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Mcp;

/// <summary>One issue as an agent sees it: where it is, what it is, and the value (masked unless allowed).</summary>
public sealed record ReportedIssue(string RecordSet, string RowKey, string Code, string Severity, string Message, string? Cell, string? Value);

/// <summary>What a simulation tells an authoring agent, with values masked and the issue list capped.</summary>
public sealed record SimulationReport(
    string Status,
    SimulationSummary Summary,
    IReadOnlyList<ReportedIssue> BatchIssues,
    IReadOnlyList<ReportedIssue> Issues,
    bool Truncated,
    bool ValuesMasked)
{
    private const int MaxIssues = 200;

    public static SimulationReport From(SimulationResult result, bool maskValues)
    {
        ArgumentNullException.ThrowIfNull(result);
        string? Show(string? value) => value is null || !maskValues ? value : ValueMask.Mask(value);
        ReportedIssue Report(string set, string rowKey, SimulationIssue issue) =>
            new(set, rowKey, issue.Code, issue.Severity.ToString(), issue.Message, issue.Cell, Show(issue.RawValue));

        var issues = result.RecordSets
            .SelectMany(set => set.Rows.SelectMany(row => row.Issues.Select(issue => Report(set.Key, row.RowKey, issue))))
            .ToList();
        return new SimulationReport(
            result.Status.ToString(),
            result.Summary,
            [.. result.BatchIssues.Select(issue => Report("", "", issue))],
            [.. issues.Take(MaxIssues)],
            issues.Count > MaxIssues,
            maskValues);
    }
}

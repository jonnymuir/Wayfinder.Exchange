using System.Text;
using System.Text.Json;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>
/// The response file for one record set, in the shape Wayfinder's bulk data review ingests: a row key
/// column (the row's source coordinate), each blueprint column's raw source text, an errors column and
/// a warnings column, and a hidden column carrying the corrections already applied, with who made
/// them, so a later round never loses an earlier round's fixes or who made them.
/// </summary>
public static class ReviewFile
{
    public const string RowKeyColumn = "rowKey";
    public const string ErrorsColumn = "errors";
    public const string WarningsColumn = "warnings";
    public const string CorrectionsColumn = "appliedCorrections";

    /// <summary>The columns Exchange adds, which a blueprint's own column keys may not use.</summary>
    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.Ordinal)
    {
        RowKeyColumn, ErrorsColumn, WarningsColumn, CorrectionsColumn,
    };

    private const string HeldNote = "Held until the other rows for this record are fixed.";

    public static string Write(
        RecordSetDefinition recordSet,
        RecordSetResult result,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> rawRows)
    {
        var columns = recordSet.Columns.Select(column => column.Key).ToList();
        var text = new StringBuilder();
        AppendLine(text, [RowKeyColumn, .. columns, ErrorsColumn, WarningsColumn, CorrectionsColumn]);
        foreach (var row in result.Rows)
        {
            var raw = rawRows.GetValueOrDefault(row.RowKey) ?? new Dictionary<string, string>();
            AppendLine(text,
            [
                row.RowKey,
                .. columns.Select(column => raw.GetValueOrDefault(column) ?? ""),
                Describe(recordSet, row, IssueSeverity.Error),
                Warnings(recordSet, row),
                row.Corrections is { Count: > 0 } corrections ? JsonSerializer.Serialize(corrections.Select(AppliedCorrection.From)) : "",
            ]);
        }

        return text.ToString();
    }

    private static string Warnings(RecordSetDefinition recordSet, SimulatedRow row)
    {
        var warnings = Describe(recordSet, row, IssueSeverity.Warning);
        return row.Status != RowStatus.Held ? warnings : string.Join("; ", new[] { warnings, HeldNote }.Where(part => part.Length > 0));
    }

    private static string Describe(RecordSetDefinition recordSet, SimulatedRow row, IssueSeverity severity) =>
        string.Join("; ", row.Issues.Where(issue => issue.Severity == severity).Select(issue => Label(recordSet, issue) + issue.Message));

    private static string Label(RecordSetDefinition recordSet, SimulationIssue issue) =>
        recordSet.Columns.Find(column => column.Key == issue.Column) is { } column ? $"{column.Header}: " : "";

    private static void AppendLine(StringBuilder text, IReadOnlyList<string> fields)
    {
        text.AppendJoin(',', fields.Select(Quote)).Append('\n');
    }

    private static string Quote(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : field;
}

/// <summary>A correction as the hidden column stores it.</summary>
internal sealed record AppliedCorrection(string Column, string? Value, string By, DateTimeOffset At)
{
    public static AppliedCorrection From(SourceCorrection correction) => new(correction.Column, correction.Value, correction.CorrectedBy, correction.CorrectedAt);

    public SourceCorrection On(string rowKey) => new(rowKey, Column, Value, By, At);
}

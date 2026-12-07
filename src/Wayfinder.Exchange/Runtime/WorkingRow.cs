using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>A row being simulated, with where it sits in its sheet and among the batch's aggregates.</summary>
internal sealed class WorkingRow(string recordSet, RecordSetLayout layout, RawRow source)
{
    public string RecordSet { get; } = recordSet;

    public string RowKey { get; } = CellReference.OfRow(layout.SheetName, source.RowNumber);

    public int RowNumber => source.RowNumber;

    public string? AggregateKey { get; set; }

    public EvaluatedRow Row { get; set; } = null!;

    public bool HasError => Row.Issues.Any(issue => issue.Severity == IssueSeverity.Error);

    /// <summary>An error about one of this row's columns, pointing at its source cell and raw value.</summary>
    public SimulationIssue ErrorAt(string column, string code, string message) => new(
        code,
        IssueSeverity.Error,
        message,
        column,
        CellReference.Of(layout.SheetName, source.RowNumber, layout.ColumnIndex(column)),
        RawAt(column));

    /// <summary>The raw text of one of this row's cells, or null when it is blank.</summary>
    public string? RawAt(string column) => layout.CellFor(source, column)?.Value;
}

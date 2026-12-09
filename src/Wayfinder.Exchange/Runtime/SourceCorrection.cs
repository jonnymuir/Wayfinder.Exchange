namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// An override applied to one source cell: the row by its key (<c>members!R12</c>), the column it replaces,
/// the new raw value (null to clear it), and who decided it and when. The extract is never changed; the
/// override is overlaid on it at every run, and kept on the row as lineage.
/// </summary>
public sealed record SourceCorrection(string RowKey, string Column, string? Value, string CorrectedBy, DateTimeOffset CorrectedAt);

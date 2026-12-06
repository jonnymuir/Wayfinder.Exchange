namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// A person's correction to one source cell, made in review: the row by its key
/// (<c>Members!R12</c>), the blueprint column it corrects, the new raw value (null to clear it), and
/// who made it and when. The source file is never changed; a correction is overlaid on it for each
/// replay, and kept on the row as lineage.
/// </summary>
public sealed record SourceCorrection(string RowKey, string Column, string? Value, string CorrectedBy, DateTimeOffset CorrectedAt);

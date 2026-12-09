using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Overlays an onboarding's overrides on the source rows as they are read, never touching the file itself.
/// Each override, already resolved by business key to a row and checked against its file's columns, replaces
/// one cell's raw value. The overrides applied to a row are given by row key, so the result carries them as
/// lineage.
/// </summary>
internal sealed class CorrectionOverlay(IReadOnlyList<SourceCorrection> corrections)
{
    private readonly Dictionary<string, List<SourceCorrection>> _byRow = corrections
        .GroupBy(c => c.RowKey, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    /// <summary>The row with any overrides to it overlaid.</summary>
    public RawRow Apply(RecordSetLayout layout, RawRow row, string rowKey) =>
        _byRow.TryGetValue(rowKey, out var overrides)
            ? RecordSetLayout.Corrected(row, overrides.ToDictionary(c => layout.ColumnIndex(c.Column), c => c.Value))
            : row;

    /// <summary>The overrides applied to the row with this key, or null when there are none.</summary>
    public IReadOnlyList<SourceCorrection>? AppliedTo(string rowKey) => _byRow.GetValueOrDefault(rowKey);
}

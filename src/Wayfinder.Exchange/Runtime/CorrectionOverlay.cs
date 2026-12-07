using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Overlays people's corrections on the source rows as they are read, never touching the file itself.
/// Each correction replaces one cell's raw value, in the first record set that reads its row. The corrections
/// applied to a row are given by row key, so the result can carry them as lineage. A correction that names a
/// row or column the batch does not have is a batch error, because silently dropping it would commit a value
/// the person did not see.
/// </summary>
internal sealed class CorrectionOverlay
{
    private readonly IReadOnlyList<RecordSetDefinition> _recordSets;
    private readonly List<RowCorrections> _rows;
    private readonly Dictionary<string, RowCorrections> _byKey;

    /// <summary>The corrections to one row, and what became of them.</summary>
    private sealed class RowCorrections(string rowKey, List<SourceCorrection> corrections)
    {
        public string RowKey { get; } = rowKey;

        public List<SourceCorrection> Corrections { get; } = corrections;

        /// <summary>Whether a record set has read the row: true once applied, false when its columns did not fit.</summary>
        public bool? Applied { get; set; }
    }

    public CorrectionOverlay(IReadOnlyList<RecordSetDefinition> recordSets, IReadOnlyList<SourceCorrection> corrections)
    {
        _recordSets = recordSets;
        _rows = [.. corrections.GroupBy(c => c.RowKey, StringComparer.Ordinal).Select(g => new RowCorrections(g.Key, [.. g]))];
        _byKey = _rows.ToDictionary(row => row.RowKey, StringComparer.Ordinal);
    }

    /// <summary>The row with any corrections to it overlaid, when this is the first record set to read it.</summary>
    public RawRow Apply(int recordSet, RecordSetLayout layout, RawRow row, string rowKey)
    {
        if (!_byKey.TryGetValue(rowKey, out var pending) || pending.Applied is not null)
        {
            return row;
        }

        var columns = _recordSets[recordSet].Columns;
        pending.Applied = pending.Corrections.All(correction => columns.Exists(c => c.Key == correction.Column));
        return pending.Applied == true
            ? RecordSetLayout.Corrected(row, pending.Corrections.ToDictionary(c => layout.ColumnIndex(c.Column), c => c.Value))
            : row;
    }

    /// <summary>The corrections applied to the row with this key, or null when there are none.</summary>
    public IReadOnlyList<SourceCorrection>? AppliedTo(string rowKey) =>
        _byKey.TryGetValue(rowKey, out var row) && row.Applied == true ? row.Corrections : null;

    /// <summary>Once every row is read: a batch error for each row whose corrections could not be applied, in the order they were given.</summary>
    public IEnumerable<SimulationIssue> Problems() => _rows.Where(row => row.Applied != true).Select(row => new SimulationIssue(
        "CORRECTION_NOT_APPLIED",
        IssueSeverity.Error,
        $"A correction names {row.RowKey}, or a column on it, that this batch does not have.",
        Cell: row.RowKey));
}

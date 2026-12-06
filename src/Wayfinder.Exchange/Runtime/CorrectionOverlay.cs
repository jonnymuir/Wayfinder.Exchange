using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Overlays people's corrections on the source rows before they are evaluated, never touching the
/// file itself. Each correction replaces one cell's raw value; the corrections applied to a row are
/// returned by row key, so the result can carry them as lineage. A correction that names a row or
/// column the batch does not have is a batch error, because silently dropping it would commit a
/// value the person did not see.
/// </summary>
internal static class CorrectionOverlay
{
    public static Dictionary<string, List<SourceCorrection>> Apply(
        IReadOnlyList<RecordSetDefinition> recordSets,
        List<RecordSetLayout> layouts,
        IReadOnlyList<SourceCorrection> corrections,
        List<SimulationIssue> batchIssues)
    {
        var applied = new Dictionary<string, List<SourceCorrection>>(StringComparer.Ordinal);
        foreach (var byRow in corrections.GroupBy(correction => correction.RowKey, StringComparer.Ordinal))
        {
            var target = Locate(recordSets, layouts, byRow.Key);
            if (target is not { } found || !byRow.All(correction => found.Set.Columns.Exists(c => c.Key == correction.Column)))
            {
                batchIssues.Add(new SimulationIssue(
                    "CORRECTION_NOT_APPLIED",
                    Blueprints.IssueSeverity.Error,
                    $"A correction names {byRow.Key}, or a column on it, that this batch does not have.",
                    Cell: byRow.Key));
                continue;
            }

            layouts[found.Index] = found.Layout.WithCells(found.Row, byRow.ToDictionary(c => found.Layout.ColumnIndex(c.Column), c => c.Value));
            applied[byRow.Key] = [.. byRow];
        }

        return applied;
    }

    private readonly record struct Target(int Index, RecordSetDefinition Set, RecordSetLayout Layout, RawRow Row);

    private static Target? Locate(IReadOnlyList<RecordSetDefinition> recordSets, List<RecordSetLayout> layouts, string rowKey)
    {
        for (var i = 0; i < layouts.Count; i++)
        {
            var row = layouts[i].DataRows.FirstOrDefault(r => CellReference.OfRow(layouts[i].SheetName, r.RowNumber) == rowKey);
            if (row is not null)
            {
                return new Target(i, recordSets[i], layouts[i], row);
            }
        }

        return null;
    }
}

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
        if (corrections.Count == 0)
        {
            return applied;
        }

        var rows = RowsByKey(layouts);
        var cellsByLayout = new Dictionary<int, Dictionary<int, IReadOnlyDictionary<int, string?>>>();
        foreach (var byRow in corrections.GroupBy(correction => correction.RowKey, StringComparer.Ordinal))
        {
            if (!rows.TryGetValue(byRow.Key, out var found) || !byRow.All(correction => recordSets[found.Index].Columns.Exists(c => c.Key == correction.Column)))
            {
                batchIssues.Add(new SimulationIssue(
                    "CORRECTION_NOT_APPLIED",
                    Blueprints.IssueSeverity.Error,
                    $"A correction names {byRow.Key}, or a column on it, that this batch does not have.",
                    Cell: byRow.Key));
                continue;
            }

            var layout = layouts[found.Index];
            var cells = cellsByLayout.TryGetValue(found.Index, out var existing) ? existing : cellsByLayout[found.Index] = [];
            cells[found.RowNumber] = byRow.ToDictionary(c => layout.ColumnIndex(c.Column), c => c.Value);
            applied[byRow.Key] = [.. byRow];
        }

        foreach (var (index, cells) in cellsByLayout)
        {
            layouts[index] = layouts[index].WithCells(cells);
        }

        return applied;
    }

    /// <summary>Every data row's key, with the record set it is in: a row key names one row in the first record set that has it.</summary>
    private static Dictionary<string, (int Index, int RowNumber)> RowsByKey(List<RecordSetLayout> layouts)
    {
        var rows = new Dictionary<string, (int Index, int RowNumber)>(StringComparer.Ordinal);
        for (var i = 0; i < layouts.Count; i++)
        {
            foreach (var row in layouts[i].DataRows)
            {
                rows.TryAdd(CellReference.OfRow(layouts[i].SheetName, row.RowNumber), (i, row.RowNumber));
            }
        }

        return rows;
    }
}

using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// The raw text of each record set's cells, after corrections, keyed the way a simulation keys its
/// rows: what a person sees, and corrects, in review. A blank cell is absent.
/// </summary>
public static class SourceView
{
    /// <returns>Record set key → row key → column key → raw text. A record set whose sheet or headers are missing has no rows.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Of(
        MappingBlueprint blueprint,
        RawBatchSnapshot snapshot,
        IReadOnlyList<SourceCorrection>? corrections = null)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        ArgumentNullException.ThrowIfNull(snapshot);
        var ignored = new List<SimulationIssue>();
        var built = blueprint.RecordSets.Select(set => RecordSetLayout.Build(set, snapshot, ignored)).ToList();
        if (built.Any(layout => layout is null))
        {
            return blueprint.RecordSets.ToDictionary(set => set.Key, _ => Empty, StringComparer.Ordinal);
        }

        var layouts = built.OfType<RecordSetLayout>().ToList();
        CorrectionOverlay.Apply(blueprint.RecordSets, layouts, corrections ?? [], ignored);
        return blueprint.RecordSets
            .Select((set, i) => (set.Key, Rows: (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>)RowsOf(set, layouts[i])))
            .ToDictionary(entry => entry.Key, entry => entry.Rows, StringComparer.Ordinal);
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Empty =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    private static Dictionary<string, IReadOnlyDictionary<string, string>> RowsOf(RecordSetDefinition set, RecordSetLayout layout) =>
        layout.DataRows.ToDictionary(
            row => CellReference.OfRow(layout.SheetName, row.RowNumber),
            row => (IReadOnlyDictionary<string, string>)set.Columns
                .Select(column => (column.Key, Cell: layout.CellFor(row, column.Key)))
                .Where(entry => entry.Cell is not null)
                .ToDictionary(entry => entry.Key, entry => entry.Cell!.Value, StringComparer.Ordinal),
            StringComparer.Ordinal);
}

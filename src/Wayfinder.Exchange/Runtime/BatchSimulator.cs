using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>The source profile has validation errors, so nothing can run. <see cref="Diagnostics"/> lists them all.</summary>
public sealed class InvalidSourceProfileException(IReadOnlyList<BlueprintDiagnostic> diagnostics)
    : Exception($"The source profile has {diagnostics.Count} problem(s).")
{
    public IReadOnlyList<BlueprintDiagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>
/// Reads an extract as its compiled source profile says and decides every row, without writing anything.
/// Pure and deterministic: no clock, no randomness, no culture.
/// </summary>
internal static class BatchSimulator
{
    /// <summary>What a run reads: the extract's sheets, the hash of the source profile's text, and the overrides to overlay.</summary>
    public sealed record Input(ISourceSheets Sheets, string ProfileHash, IReadOnlyList<SourceCorrection> Overrides);

    /// <summary>
    /// Reads every record set's rows, a row at a time, and decides each one, with the overrides overlaid on
    /// their cells. With a <paramref name="folder"/>, the rows are kept on disk rather than in memory, so a run
    /// holds only the row it is working on and the keys other rows look up.
    /// </summary>
    /// <exception cref="InvalidSourceProfileException">The source profile has validation errors.</exception>
    public static SourceRows Run(MappingBlueprint blueprint, Input input, SpillFolder? folder)
    {
        var diagnostics = MappingBlueprintValidator.Validate(blueprint);
        if (diagnostics.Count > 0)
        {
            throw new InvalidSourceProfileException(diagnostics);
        }

        var rows = new SourceRows(blueprint, input.ProfileHash, input.Sheets.Hash, folder);
        var batchIssues = new List<SimulationIssue>();
        var layouts = blueprint.RecordSets.Select(r => RecordSetLayout.Build(r, input.Sheets, batchIssues)).ToList();
        if (layouts.Any(layout => layout is null))
        {
            return rows.Finish(batchIssues);
        }

        var overlay = new CorrectionOverlay(input.Overrides);
        var pass = new RecordSetPass(new RowEvaluator(blueprint), new AggregateLinker(blueprint.RecordSets, folder), overlay);
        for (var i = 0; i < blueprint.RecordSets.Count; i++)
        {
            pass.Read(blueprint.RecordSets[i], layouts[i]!, rows);
        }

        return rows.Finish(batchIssues);
    }

    /// <summary>Reads one record set at a time: each row overlaid with its overrides, read, linked to its parent and kept.</summary>
    private sealed class RecordSetPass(RowEvaluator evaluator, AggregateLinker linker, CorrectionOverlay overlay)
    {
        public void Read(RecordSetDefinition recordSet, RecordSetLayout layout, SourceRows rows)
        {
            linker.Begin(recordSet);
            var kept = rows.Add(recordSet.Key);
            foreach (var raw in layout.DataRows())
            {
                var rowKey = CellReference.OfRow(layout.SheetName, raw.RowNumber);
                var source = overlay.Apply(layout, raw, rowKey);
                var working = new WorkingRow(recordSet.Key, layout, source) { Row = evaluator.Evaluate(recordSet, layout, source) };
                linker.ResolveParent(recordSet, working);
                linker.Key(recordSet, working);
                kept.Add(new SimulatedRow(rowKey, raw.RowNumber, RowStatus.Clean, working.AggregateKey, working.Row.Values, working.Row.Issues, overlay.AppliedTo(rowKey)));
            }

            rows.Duplicates(linker.Duplicates(recordSet, layout));
        }
    }
}

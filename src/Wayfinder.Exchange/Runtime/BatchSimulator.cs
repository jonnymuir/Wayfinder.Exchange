using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Runtime;

/// <summary>The blueprint has validation errors, so it cannot run. <see cref="Diagnostics"/> lists them all.</summary>
public sealed class InvalidMappingBlueprintException(IReadOnlyList<BlueprintDiagnostic> diagnostics)
    : Exception($"The mapping blueprint has {diagnostics.Count} problem(s); validate it to see them.")
{
    public IReadOnlyList<BlueprintDiagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>
/// Runs a mapping blueprint over a source snapshot and decides every row, without writing
/// anything. Pure and deterministic: no clock, no randomness, no culture, no I/O.
/// </summary>
public static class BatchSimulator
{
    /// <exception cref="MappingBlueprintYamlException">The blueprint text is not well-formed.</exception>
    /// <exception cref="InvalidMappingBlueprintException">The blueprint has validation errors.</exception>
    /// <param name="functions">The function packs the host installed, for blueprints that require them; built-in functions only when null.</param>
    /// <param name="corrections">People's corrections to overlay on the source cells, as a replay after review applies them.</param>
    public static SimulationResult Simulate(
        string blueprintYaml,
        RawBatchSnapshot snapshot,
        CalculationFunctionRegistry? functions = null,
        IReadOnlyList<SourceCorrection>? corrections = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Simulate(MappingBlueprintYaml.Deserialize(blueprintYaml), MappingBlueprintYaml.Hash(blueprintYaml), snapshot, new RunOptions(functions, corrections ?? []));
    }

    /// <summary>Simulates a blueprint already in memory, such as one compiled from a source profile; <paramref name="hash"/> names its text.</summary>
    internal static SimulationResult Simulate(MappingBlueprint blueprint, string hash, RawBatchSnapshot snapshot, RunOptions options)
    {
        using var rows = Run(blueprint, hash, new SnapshotSheets(snapshot), options, folder: null);
        return rows.Materialise();
    }

    /// <summary>The function packs a run may call, and the corrections it overlays on the source cells.</summary>
    internal readonly record struct RunOptions(CalculationFunctionRegistry? Functions, IReadOnlyList<SourceCorrection> Corrections);

    /// <summary>
    /// Reads every record set's rows, a row at a time, and decides each one. With a <paramref name="folder"/>,
    /// the rows are kept on disk rather than in memory, so a run holds only the row it is working on and the
    /// keys other rows look up.
    /// </summary>
    /// <exception cref="InvalidMappingBlueprintException">The blueprint has validation errors.</exception>
    internal static SourceRows Run(MappingBlueprint blueprint, string hash, ISourceSheets sheets, RunOptions options, SpillFolder? folder)
    {
        var diagnostics = MappingBlueprintValidator.Validate(blueprint, options.Functions);
        if (diagnostics.Count > 0)
        {
            throw new InvalidMappingBlueprintException(diagnostics);
        }

        var rows = new SourceRows(blueprint, hash, sheets.Hash, folder);
        var batchIssues = new List<SimulationIssue>();
        var layouts = blueprint.RecordSets.Select(r => RecordSetLayout.Build(r, sheets, batchIssues)).ToList();
        if (layouts.Any(layout => layout is null))
        {
            return rows.Finish(batchIssues);
        }

        var overlay = new CorrectionOverlay(blueprint.RecordSets, options.Corrections);
        var pass = new RecordSetPass(new RowEvaluator(blueprint, new ExpressionRunner(blueprint, options.Functions)), new AggregateLinker(blueprint.RecordSets, folder), overlay);
        var setIssues = new List<SimulationIssue>();
        for (var i = 0; i < blueprint.RecordSets.Count; i++)
        {
            setIssues.AddRange(pass.Read(i, blueprint.RecordSets[i], layouts[i]!, rows));
        }

        return rows.Finish([.. batchIssues, .. overlay.Problems(), .. setIssues]);
    }

    /// <summary>Reads one record set at a time: each row overlaid with its corrections, evaluated, linked to its parent and kept.</summary>
    private sealed class RecordSetPass(RowEvaluator evaluator, AggregateLinker linker, CorrectionOverlay overlay)
    {
        /// <returns>The record set's batch issues: a row count out of range, and codes that reject the batch.</returns>
        public List<SimulationIssue> Read(int index, RecordSetDefinition recordSet, RecordSetLayout layout, SourceRows rows)
        {
            linker.Begin(recordSet);
            var kept = rows.Add(recordSet.Key);
            var unmapped = new List<SimulationIssue>();
            foreach (var raw in layout.DataRows())
            {
                var rowKey = CellReference.OfRow(layout.SheetName, raw.RowNumber);
                var source = overlay.Apply(index, layout, raw, rowKey);
                var working = new WorkingRow(recordSet.Key, layout, source);
                working.Row = evaluator.Evaluate(recordSet, layout, source, (values, issues) => linker.ResolveParent(recordSet, working, values, issues));
                linker.Key(recordSet, working);
                if (working.Row.FailsBatch)
                {
                    unmapped.Add(new SimulationIssue("UNMAPPED_CODE", IssueSeverity.Error, $"{rowKey} has a code its lookup does not allow to pass.", Cell: rowKey));
                }

                kept.Add(new SimulatedRow(rowKey, raw.RowNumber, RowStatus.Clean, working.AggregateKey, working.Row.Values, working.Row.Issues, overlay.AppliedTo(rowKey)));
            }

            rows.Duplicates(linker.Duplicates(recordSet, layout));
            return [.. RowCount(recordSet, kept.Count), .. unmapped];
        }

        private static IEnumerable<SimulationIssue> RowCount(RecordSetDefinition recordSet, int rows)
        {
            if (rows < recordSet.MinRows || rows > recordSet.MaxRows)
            {
                var count = rows.ToString(CultureInfo.InvariantCulture);
                yield return new SimulationIssue(
                    "ROW_COUNT_OUT_OF_RANGE",
                    IssueSeverity.Error,
                    $"{recordSet.Key} has {count} rows; expected {recordSet.MinRows?.ToString(CultureInfo.InvariantCulture) ?? "0"} to {recordSet.MaxRows?.ToString(CultureInfo.InvariantCulture) ?? "any number"}.");
            }
        }
    }
}

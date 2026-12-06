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
        var diagnostics = MappingBlueprintValidator.Validate(blueprint, options.Functions);
        if (diagnostics.Count > 0)
        {
            throw new InvalidMappingBlueprintException(diagnostics);
        }

        var batchIssues = new List<SimulationIssue>();
        var layouts = blueprint.RecordSets.Select(r => RecordSetLayout.Build(r, snapshot, batchIssues)).ToList();
        var recordSets = layouts.All(layout => layout is not null)
            ? Run(blueprint, [.. layouts.OfType<RecordSetLayout>()], batchIssues, options)
            : [];

        return new SimulationResult
        {
            BlueprintKey = blueprint.Key,
            BlueprintVersion = blueprint.Version,
            BlueprintHash = hash,
            SourceFileHash = snapshot.SourceFileHash,
            Status = batchIssues.Any(i => i.Severity == IssueSeverity.Error) ? BatchStatus.Rejected : BatchStatus.Completed,
            BatchIssues = batchIssues,
            Summary = Summarise(recordSets),
            RecordSets = recordSets,
        };
    }

    /// <summary>The function packs a run may call, and the corrections it overlays on the source cells.</summary>
    internal readonly record struct RunOptions(CalculationFunctionRegistry? Functions, IReadOnlyList<SourceCorrection> Corrections);

    private static List<RecordSetResult> Run(MappingBlueprint blueprint, List<RecordSetLayout> layouts, List<SimulationIssue> batchIssues, RunOptions options)
    {
        var corrections = CorrectionOverlay.Apply(blueprint.RecordSets, layouts, options.Corrections, batchIssues);
        var evaluator = new RowEvaluator(blueprint, new ExpressionRunner(blueprint, options.Functions));
        var linker = new AggregateLinker();
        var bySet = new List<(RecordSetDefinition Set, List<WorkingRow> Rows)>();
        for (var i = 0; i < blueprint.RecordSets.Count; i++)
        {
            var recordSet = blueprint.RecordSets[i];
            var layout = layouts[i];
            var rows = new List<WorkingRow>();
            foreach (var raw in layout.DataRows)
            {
                var working = new WorkingRow(recordSet.Key, layout, raw);
                working.Row = evaluator.Evaluate(recordSet, layout, raw, (values, issues) => linker.ResolveParent(recordSet, working, values, issues));
                rows.Add(working);
            }

            linker.Index(recordSet, rows);
            CheckBatchRules(recordSet, rows, batchIssues);
            bySet.Add((recordSet, rows));
        }

        var held = AggregateLinker.HoldAggregates([.. bySet.SelectMany(s => s.Rows)]);
        return [.. bySet.Select(s => new RecordSetResult(s.Set.Key, [.. s.Rows.Select(r => ToResult(r, held, corrections.GetValueOrDefault(r.RowKey)))]))];
    }

    private static void CheckBatchRules(RecordSetDefinition recordSet, List<WorkingRow> rows, List<SimulationIssue> batchIssues)
    {
        if (rows.Count < recordSet.MinRows || rows.Count > recordSet.MaxRows)
        {
            var count = rows.Count.ToString(CultureInfo.InvariantCulture);
            batchIssues.Add(new SimulationIssue(
                "ROW_COUNT_OUT_OF_RANGE",
                IssueSeverity.Error,
                $"{recordSet.Key} has {count} rows; expected {recordSet.MinRows?.ToString(CultureInfo.InvariantCulture) ?? "0"} to {recordSet.MaxRows?.ToString(CultureInfo.InvariantCulture) ?? "any number"}."));
        }

        foreach (var row in rows.Where(r => r.Row.FailsBatch))
        {
            batchIssues.Add(new SimulationIssue("UNMAPPED_CODE", IssueSeverity.Error, $"{row.RowKey} has a code its lookup does not allow to pass.", Cell: row.RowKey));
        }
    }

    private static SimulatedRow ToResult(WorkingRow row, IReadOnlySet<string> held, IReadOnlyList<SourceCorrection>? corrections)
    {
        var status = row.HasError ? RowStatus.Error
            : row.AggregateKey is not null && held.Contains(row.AggregateKey) ? RowStatus.Held
            : row.Row.Issues.Count > 0 ? RowStatus.Warning
            : RowStatus.Clean;
        return new SimulatedRow(row.RowKey, row.Row.Source.RowNumber, status, row.AggregateKey, row.Row.Values, row.Row.Issues, corrections);
    }

    private static SimulationSummary Summarise(List<RecordSetResult> recordSets)
    {
        var rows = recordSets.SelectMany(r => r.Rows).ToList();
        var aggregates = rows.Where(r => r.AggregateKey is not null).GroupBy(r => r.AggregateKey, StringComparer.Ordinal).ToList();
        var heldAggregates = aggregates.Count(g => g.Any(r => r.Status is RowStatus.Error or RowStatus.Held));
        return new SimulationSummary(
            TotalRows: rows.Count,
            CleanRows: rows.Count(r => r.Status == RowStatus.Clean),
            WarningRows: rows.Count(r => r.Status == RowStatus.Warning),
            ErrorRows: rows.Count(r => r.Status == RowStatus.Error),
            HeldRows: rows.Count(r => r.Status == RowStatus.Held),
            CommittableAggregates: aggregates.Count - heldAggregates,
            HeldAggregates: heldAggregates);
    }
}

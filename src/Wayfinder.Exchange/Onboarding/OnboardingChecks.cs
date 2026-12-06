using System.Globalization;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>How a run reconciled with one of the incumbent's figures.</summary>
public sealed record ControlOutcome(string Name, decimal Expected, decimal Actual, decimal Difference, bool Reconciled);

/// <summary>One group of a reconciliation: expected, actual and the difference.</summary>
public sealed record ReconcileGroup(string Group, decimal Expected, decimal Actual, decimal Difference);

/// <summary>How a run reconciled group by group.</summary>
public sealed record ReconcileOutcome(string Name, IReadOnlyList<ReconcileGroup> Groups, bool Reconciled);

/// <summary>One value a worked example expected and did not get.</summary>
public sealed record ExampleMismatch(string Table, string Column, string Expected, string? Actual);

/// <summary>Whether a worked example held, and if not, what differed or why there was nothing to compare.</summary>
public sealed record ExampleOutcome(string Name, bool Passed, IReadOnlyList<ExampleMismatch> Mismatches, string? Problem = null);

/// <summary>
/// The onboarding's checks, over the target rows a load would write: control totals, reconciliations
/// group by group, and worked examples value by value.
/// </summary>
internal sealed class OnboardingChecks(OnboardingDefinition onboarding, SourceProfile profile, SimulationResult source, IReadOnlyList<TargetTableResult> targets, ExpressionRunner runner)
{
    private IEnumerable<TargetRow> Loaded(string table) => targets.Single(t => t.Table == table).Rows.Where(r => r.WouldLoad);

    public IReadOnlyList<ControlOutcome> Controls() => [.. onboarding.Controls.Select(control =>
    {
        var actual = control.Rows is { } table
            ? Loaded(table).Count()
            : Loaded(control.Sum!.Split('.')[0]).Sum(row => Number(row.Values.GetValueOrDefault(control.Sum.Split('.')[1])));
        return new ControlOutcome(control.Name, control.Expect, actual, actual - control.Expect, actual == control.Expect);
    })];

    public IReadOnlyList<ReconcileOutcome> Reconciliations() => [.. onboarding.Reconcile.Select(item =>
    {
        var actual = Loaded(item.Target)
            .GroupBy(row => Text(runner.Evaluate(item.GroupBy, row.Values).Value) ?? "", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(row => Number(row.Values.GetValueOrDefault(item.Sum))), StringComparer.Ordinal);
        var groups = item.Expect.Keys.Concat(actual.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(g => new ReconcileGroup(g, item.Expect.GetValueOrDefault(g), actual.GetValueOrDefault(g), actual.GetValueOrDefault(g) - item.Expect.GetValueOrDefault(g)))
            .ToList();
        return new ReconcileOutcome(item.Name, groups, groups.All(g => g.Difference == 0));
    })];

    public IReadOnlyList<ExampleOutcome> Examples() => [.. onboarding.Examples.Select(Example)];

    private ExampleOutcome Example(WorkedExample example)
    {
        var (file, key) = example.Source.First();
        var keyColumn = profile.Files[file].Key!;
        var sourceRow = source.RecordSets.Single(s => s.Key == file).Rows.FirstOrDefault(r => BusinessKey.Text(r.Values.GetValueOrDefault(keyColumn)) == key);
        if (sourceRow is null)
        {
            return new ExampleOutcome(example.Name, false, [], $"The extract has no {file} row with key '{key}'.");
        }

        var mismatches = new List<ExampleMismatch>();
        foreach (var (table, expected) in example.Expect)
        {
            var row = targets.Single(t => t.Table == table).Rows.FirstOrDefault(r => r.SourceRow == sourceRow.RowKey);
            if (row is not { WouldLoad: true })
            {
                mismatches.Add(new ExampleMismatch(table, "*", "a row that loads", $"none: the row is {(row?.Status ?? sourceRow.Status).ToString().ToLowerInvariant()}"));
                continue;
            }

            mismatches.AddRange(expected
                .Where(pair => !Same(pair.Value, Text(row.Values.GetValueOrDefault(pair.Key))))
                .Select(pair => new ExampleMismatch(table, pair.Key, pair.Value, Text(row.Values.GetValueOrDefault(pair.Key)))));
        }

        return new ExampleOutcome(example.Name, mismatches.Count == 0, mismatches);
    }

    /// <summary>A value as the result writes it: dates as yyyy-MM-dd, numbers and GUIDs invariantly.</summary>
    public static string? Text(object? value) => value switch
    {
        null => null,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static bool Same(string expected, string? actual) =>
        decimal.TryParse(expected, NumberStyles.Number, CultureInfo.InvariantCulture, out var e) && decimal.TryParse(actual, NumberStyles.Number, CultureInfo.InvariantCulture, out var a)
            ? e == a
            : string.Equals(expected, actual, StringComparison.Ordinal);

    private static decimal Number(object? value) => value is decimal or long or int ? Convert.ToDecimal(value, CultureInfo.InvariantCulture) : 0m;
}

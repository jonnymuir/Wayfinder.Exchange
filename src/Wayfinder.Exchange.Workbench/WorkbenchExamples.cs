using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// A worked example as a person checks it: the member it follows, whether it holds, and every value it expects beside
/// the value the run gave, so what is right shows as well as what is not.
/// </summary>
public sealed record ExampleView(string Name, bool Passed, string File, string Key, string? Problem, IReadOnlyList<ExampleValue> Values);

/// <summary>One value a worked example expects: where, what it expects, what the run gave (none when the row does not load), and whether they agree.</summary>
public sealed record ExampleValue(string Table, string Column, string Expected, string? Actual, bool Matches);

/// <summary>Lays each worked example's expected values beside what the run gave.</summary>
internal static class WorkbenchExamples
{
    public static IReadOnlyList<ExampleView> Of(OnboardingRun run, SourceProfile profile, IReadOnlyList<ExampleOutcome> outcomes) =>
        [.. run.Onboarding.Examples.Zip(outcomes, (example, outcome) => Of(run, profile, example, outcome))];

    private static ExampleView Of(OnboardingRun run, SourceProfile profile, WorkedExample example, ExampleOutcome outcome)
    {
        var (file, key) = example.Source.First();
        var root = Root(run, profile, file, key);
        var values = example.Expect.SelectMany(table => table.Value.Select(expected =>
        {
            var row = root is null ? null : run.Result.Targets.FirstOrDefault(t => t.Table == table.Key)?.Rows.FirstOrDefault(r => r.SourceRow == root.RowKey && r.WouldLoad);
            var off = outcome.Mismatches.Any(m => m.Table == table.Key && (m.Column == expected.Key || m.Column == "*"));
            return new ExampleValue(table.Key, expected.Key, expected.Value, row is null ? null : ValueText.Of(row.Values.GetValueOrDefault(expected.Key)), !off && outcome.Problem is null);
        }));
        return new ExampleView(example.Name, outcome.Passed, file, key, outcome.Problem, [.. values]);
    }

    private static SimulatedRow? Root(OnboardingRun run, SourceProfile profile, string file, string key) =>
        profile.Files.GetValueOrDefault(file) is { Key: { } keyColumn }
            ? run.Result.Sources.RecordSets.FirstOrDefault(s => s.Key == file)?.Rows.FirstOrDefault(r => BusinessKey.Text(r.Values.GetValueOrDefault(keyColumn)) == key)
            : null;
}

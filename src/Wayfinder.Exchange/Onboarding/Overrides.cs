using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Turns a package's overrides into corrections on this extract: each business key is found in its
/// record set's rowKey column, and the override becomes a correction on that row, by the person who
/// decided it, on the day they did. A key the extract no longer has, or has more than once, is a
/// problem, never skipped.
/// </summary>
internal static class Overrides
{
    public static IReadOnlyList<SourceCorrection> Resolve(
        OnboardingDefinition onboarding, MappingBlueprint blueprint, ISourceSheets extract, List<BlueprintDiagnostic> problems)
    {
        var corrections = new List<SourceCorrection>();
        var found = onboarding.Overrides.GroupBy(item => item.File, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => RowsWithKeys(blueprint.RecordSets.Single(r => r.Key == g.Key), extract, g.Select(item => item.Key.Trim())), StringComparer.Ordinal);
        for (var i = 0; i < onboarding.Overrides.Count; i++)
        {
            var item = onboarding.Overrides[i];
            var set = blueprint.RecordSets.Single(r => r.Key == item.File);
            var (sheet, rows) = found[item.File];
            var matches = rows.GetValueOrDefault(item.Key.Trim()) ?? [];
            if (matches.Count != 1)
            {
                problems.Add(new BlueprintDiagnostic(
                    matches.Count == 0 ? "OVERRIDE_KEY_NOT_FOUND" : "OVERRIDE_KEY_AMBIGUOUS",
                    $"overrides[{i}]",
                    $"{set.Key} has {matches.Count} rows with {set.RowKey} '{item.Key}'; an override applies to exactly one."));
                continue;
            }

            var on = DateOnly.ParseExact(item.On, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            corrections.Add(new SourceCorrection(
                CellReference.OfRow(sheet, matches[0]), item.Column, item.Value, item.By, new DateTimeOffset(on, TimeOnly.MinValue, TimeSpan.Zero)));
        }

        return corrections;
    }

    /// <summary>One pass over a file: the numbers of the rows whose key cell, trimmed, is one of the keys overridden.</summary>
    private static (string? Sheet, Dictionary<string, List<int>> Rows) RowsWithKeys(RecordSetDefinition set, ISourceSheets extract, IEnumerable<string> keys)
    {
        var rows = keys.Distinct(StringComparer.Ordinal).ToDictionary(key => key, _ => new List<int>(), StringComparer.Ordinal);
        var layout = RecordSetLayout.Build(set, extract, []);
        foreach (var row in layout?.DataRows() ?? [])
        {
            if (layout!.CellFor(row, set.RowKey!)?.Value.Trim() is { } key && rows.TryGetValue(key, out var numbers))
            {
                numbers.Add(row.RowNumber);
            }
        }

        return (layout?.SheetName, rows);
    }
}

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
        OnboardingDefinition onboarding, MappingBlueprint blueprint, RawBatchSnapshot extract, List<BlueprintDiagnostic> problems)
    {
        var corrections = new List<SourceCorrection>();
        var files = new Dictionary<string, (RecordSetLayout? Layout, ILookup<string, RawRow> Rows)>(StringComparer.Ordinal);
        for (var i = 0; i < onboarding.Overrides.Count; i++)
        {
            var item = onboarding.Overrides[i];
            var set = blueprint.RecordSets.Single(r => r.Key == item.File);
            if (!files.TryGetValue(set.Key, out var file))
            {
                var built = RecordSetLayout.Build(set, extract, []);
                var keyed = (built?.DataRows ?? []).Select(row => (Key: built!.CellFor(row, set.RowKey!)?.Value.Trim(), Row: row)).Where(pair => pair.Key is not null);
                file = files[set.Key] = (built, keyed.ToLookup(pair => pair.Key!, pair => pair.Row, StringComparer.Ordinal));
            }

            var layout = file.Layout;
            var rows = file.Rows[item.Key.Trim()].ToList();
            if (rows.Count != 1)
            {
                problems.Add(new BlueprintDiagnostic(
                    rows.Count == 0 ? "OVERRIDE_KEY_NOT_FOUND" : "OVERRIDE_KEY_AMBIGUOUS",
                    $"overrides[{i}]",
                    $"{set.Key} has {rows.Count} rows with {set.RowKey} '{item.Key}'; an override applies to exactly one."));
                continue;
            }

            var on = DateOnly.ParseExact(item.On, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            corrections.Add(new SourceCorrection(
                CellReference.OfRow(layout!.SheetName, rows[0].RowNumber), item.Column, item.Value, item.By, new DateTimeOffset(on, TimeOnly.MinValue, TimeSpan.Zero)));
        }

        return corrections;
    }
}

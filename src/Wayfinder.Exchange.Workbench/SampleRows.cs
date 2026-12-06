using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Workbench;

/// <summary>A sample target row as the workbench shows it: each column's value, and the source values that column read, so a transform can be seen working.</summary>
internal static class SampleRows
{
    public static SampleRow Of(TargetRow row, TargetTable table, SourceProfile profile, OnboardingRun run)
    {
        var sources = run.Result.Sources.RecordSets;
        var sourceRow = sources.Single(s => s.Key == table.From).Rows.FirstOrDefault(r => r.RowKey == row.SourceRow);
        var inputs = table.Columns.ToDictionary(
            c => c.Key,
            c => (IReadOnlyDictionary<string, string?>)MappingReads.Of(c.Value, run.Mapping).ToDictionary(
                name => name,
                name => run.Onboarding.Constants.TryGetValue(name, out var constant) ? constant : Input(name, sourceRow, table.From, profile, sources),
                StringComparer.Ordinal),
            StringComparer.Ordinal);
        return new SampleRow(
            row.SourceRow,
            row.Key,
            row.Status.ToString(),
            row.Values.ToDictionary(v => v.Key, v => ValueText.Of(v.Value), StringComparer.Ordinal),
            inputs,
            [.. row.Issues.Select(i => $"{i.Code}: {i.Message}")]);
    }

    /// <summary>A name's value for this source row: one of its columns, or <c>file.column</c> of the row it belongs to.</summary>
    private static string? Input(string name, SimulatedRow? row, string file, SourceProfile profile, IReadOnlyList<RecordSetResult> sources)
    {
        if (row is null)
        {
            return null;
        }

        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return ValueText.Of(row.Values.GetValueOrDefault(name));
        }

        var parent = name[..dot];
        var link = profile.Files[file].BelongsTo.GetValueOrDefault(parent);
        var parentKey = profile.Files.GetValueOrDefault(parent)?.Key;
        var parentRow = link is null || parentKey is null ? null : sources.Single(s => s.Key == parent).Rows
            .FirstOrDefault(r => BusinessKey.Text(r.Values.GetValueOrDefault(parentKey)) == BusinessKey.Text(row.Values.GetValueOrDefault(link)));
        return ValueText.Of(parentRow?.Values.GetValueOrDefault(name[(dot + 1)..]));
    }
}

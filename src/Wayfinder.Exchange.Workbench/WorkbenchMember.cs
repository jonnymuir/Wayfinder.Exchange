using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// One member, found by business key: every source row that belongs to them, file by file, and every new-system row
/// they make, table by table, each value with the source values it was made from. A member loads whole or not at
/// all, so this is the unit a person decides about.
/// </summary>
public sealed record MemberView(string Key, string File, string Status, IReadOnlyList<MemberSource> Sources, IReadOnlyList<MemberTable> Tables, string? CannotMakeExample);

/// <summary>A file's rows that belong to the member.</summary>
public sealed record MemberSource(string File, IReadOnlyList<MemberSourceRow> Rows);

/// <summary>A source row: its values as read, its problems, and the overrides applied to it (column and who decided).</summary>
public sealed record MemberSourceRow(string Row, string Status, IReadOnlyDictionary<string, string?> Values, IReadOnlyList<string> Issues, IReadOnlyList<string> Overrides);

/// <summary>A table's rows the member makes, each value with the source values it read.</summary>
public sealed record MemberTable(string Table, IReadOnlyList<SampleRow> Rows);

/// <summary>Builds a member's view from a run, and a worked example from what they load as.</summary>
internal sealed class WorkbenchMember(OnboardingRun run, SourceProfile profile)
{
    /// <summary>The member whose root row in an unparented, keyed file has this business key; null when the extract has none.</summary>
    public MemberView? Find(string key)
    {
        var root = Root(key);
        if (root is null)
        {
            return null;
        }

        var (file, row) = root.Value;
        var sources = run.Result.Sources.RecordSets
            .Select(set => new MemberSource(set.Key, [.. set.Rows.Where(r => r.AggregateKey == row.RowKey).Select(Source)]))
            .Where(s => s.Rows.Count > 0);
        var tables = run.Result.Targets
            .Select(t => new MemberTable(t.Table, [.. t.Rows.Where(r => r.AggregateKey == row.RowKey).Select(r => SampleRows.Of(r, run.Mapping.Targets[t.Table], profile, run))]))
            .Where(t => t.Rows.Count > 0);
        return new MemberView(key, file, row.Status.ToString(), [.. sources], [.. tables], CannotMakeExample(row));
    }

    /// <summary>A worked example of the member: their key, and every value of each row made from their root row that loads, references aside.</summary>
    public IReadOnlyList<YamlField>? Example(string key, string name)
    {
        if (Root(key) is not { } root || CannotMakeExample(root.Row) is not null)
        {
            return null;
        }

        var expect = run.Result.Targets
            .Select(t => (Table: t.Table, Row: t.Rows.FirstOrDefault(r => r.SourceRow == root.Row.RowKey && r.WouldLoad)))
            .Where(t => t.Row is not null)
            .Select(t => new YamlField(t.Table, null, [.. Values(t.Table, t.Row!)]))
            .Where(t => t.Children!.Count > 0)
            .ToList();
        return [new YamlField("name", name), new YamlField("source", null, [new YamlField(root.File, key)]), new YamlField("expect", null, expect)];
    }

    private IEnumerable<YamlField> Values(string table, TargetRow row) =>
        run.Mapping.Targets[table].Columns
            .Where(c => !TargetReferences.IsReference(c.Value, run.Mapping.Targets, out _, out _))
            .Select(c => (c.Key, Text: ValueText.Of(row.Values.GetValueOrDefault(c.Key))))
            .Where(c => c.Text is not null)
            .Select(c => new YamlField(c.Key, c.Text));

    private static string? CannotMakeExample(SimulatedRow root) =>
        root.Status is RowStatus.Clean or RowStatus.Warning ? null : "The member does not load yet, so there is nothing to show as the worked example.";

    private (string File, SimulatedRow Row)? Root(string key)
    {
        foreach (var set in run.Result.Sources.RecordSets)
        {
            var file = profile.Files.GetValueOrDefault(set.Key);
            if (file is { Key: { } keyColumn, BelongsTo.Count: 0 } && set.Rows.FirstOrDefault(r => BusinessKey.Text(r.Values.GetValueOrDefault(keyColumn)) == key.Trim()) is { } row)
            {
                return (set.Key, row);
            }
        }

        return null;
    }

    private static MemberSourceRow Source(SimulatedRow row) => new(
        row.RowKey,
        row.Status.ToString(),
        row.Values.ToDictionary(v => v.Key, v => ValueText.Of(v.Value), StringComparer.Ordinal),
        [.. row.Issues.Select(i => $"{i.Code}: {i.Message}")],
        [.. (row.Corrections ?? []).Select(c => $"{c.Column}, decided by {c.CorrectedBy}")]);
}

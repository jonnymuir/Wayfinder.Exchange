using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// One kind of problem, by its code: how many rows have it, how serious it is (<c>error</c>, <c>held</c> or
/// <c>warning</c>), and the first of those rows.
/// </summary>
public sealed record ExceptionGroup(string Code, string Severity, int Rows, IReadOnlyList<ExceptionRow> Shown);

/// <summary>
/// One row with a problem: where it is, its source row, what is wrong, the member it belongs to, and how it can be
/// fixed: by an override of its source cell, when it has one, or in the rule behind it.
/// </summary>
public sealed record ExceptionRow(string Where, string SourceRow, string Message, string? Member, OverrideTarget? Override, RuleLink? Rule);

/// <summary>The source cell an override would change: the file, the row's business key, the column, and the value it holds now.</summary>
public sealed record OverrideTarget(string File, string Key, string Column, string? RawValue, string? Cell);

/// <summary>Where the rule behind a problem is: a file of the workspace, a path in it, and its line.</summary>
public sealed record RuleLink(string Role, string Path, int? Line);

/// <summary>Groups a run's problems by code, so a person can decide about each kind together, and says how each row can be fixed.</summary>
internal sealed class WorkbenchExceptions(OnboardingRun run, SourceProfile profile, OnboardingInputs inputs)
{
    public const int Shown = 50;

    private readonly Dictionary<string, string> _members = Members(run.Result.Sources, profile);

    public IReadOnlyList<ExceptionGroup> Groups()
    {
        var found = Source().Concat(Targets()).ToList();
        return [.. found.GroupBy(f => (f.Code, f.Severity))
            .OrderBy(g => Rank(g.Key.Severity)).ThenByDescending(g => g.Count()).ThenBy(g => g.Key.Code, StringComparer.Ordinal)
            .Select(g => new ExceptionGroup(g.Key.Code, g.Key.Severity, g.Count(), [.. g.Take(Shown).Select(f => f.Row)]))];
    }

    private sealed record Found(string Code, string Severity, ExceptionRow Row);

    private static int Rank(string severity) => severity switch { "error" => 0, "held" => 1, _ => 2 };

    private IEnumerable<Found> Source() =>
        run.Result.Sources.RecordSets.SelectMany(set => set.Rows.SelectMany(row => row.Issues.Select(issue => new Found(
            issue.Code,
            Severity(issue),
            new ExceptionRow($"{set.Key} (extract)", row.RowKey, issue.Message, Member(row.AggregateKey), Override(set, row, issue), SourceRule(set, issue))))));

    private IEnumerable<Found> Targets() =>
        run.Result.Targets.SelectMany(table => table.Rows.SelectMany(row => row.Issues.Select(issue => new Found(
            issue.Code,
            Severity(issue),
            new ExceptionRow(table.Table, row.SourceRow, issue.Message, Member(row.AggregateKey), TargetOverride(table, row, issue), TargetRule(table, issue))))));

    private static string Severity(SimulationIssue issue) =>
        issue.Code == "AGGREGATE_HELD" ? "held" : issue.Severity == IssueSeverity.Error ? "error" : "warning";

    private string? Member(string? aggregate) => aggregate is not null && _members.TryGetValue(aggregate, out var key) ? key : null;

    /// <summary>A source cell can be overridden when its file is keyed, the row's key was read, and the problem names a column.</summary>
    private OverrideTarget? Override(RecordSetResult set, SimulatedRow row, SimulationIssue issue)
    {
        var overridable = issue.Column is not null && issue.Code != "AGGREGATE_HELD";
        return overridable && KeyOf(set, row) is { } key ? new OverrideTarget(set.Key, key, issue.Column!, issue.RawValue, issue.Cell) : null;
    }

    /// <summary>
    /// A problem with a new-system column that reads exactly one column of the row it is made from can be fixed by an
    /// override of that source cell, such as a mistyped date of birth the incumbent holds.
    /// </summary>
    private OverrideTarget? TargetOverride(TargetTableResult table, TargetRow row, SimulationIssue issue)
    {
        var target = run.Mapping.Targets[table.Table];
        var reads = TargetColumn(table, issue) is { } column && target.Columns.TryGetValue(column, out var expression) ? MappingReads.Of(expression, run.Mapping) : [];
        var set = run.Result.Sources.RecordSets.FirstOrDefault(s => s.Key == target.From);
        var source = set?.Rows.FirstOrDefault(r => r.RowKey == row.SourceRow);
        var read = reads.Count == 1 && profile.Files.GetValueOrDefault(target.From)?.Columns.ContainsKey(reads[0]) == true ? reads[0] : null;
        return read is not null && source is not null && KeyOf(set!, source) is { } key
            ? new OverrideTarget(target.From, key, read, null, row.SourceRow)
            : null;
    }

    private string? KeyOf(RecordSetResult set, SimulatedRow row)
    {
        var keyColumn = profile.Files.GetValueOrDefault(set.Key)?.Key;
        return keyColumn is not null && row.Values.GetValueOrDefault(keyColumn) is { } value ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
    }

    private RuleLink? SourceRule(RecordSetResult set, SimulationIssue issue) =>
        issue.Column is { } column ? Rule(new RuleFile(WorkspaceFile.Source, inputs.SourceYaml), $"files.{set.Key}.columns.{column}") : null;

    private RuleLink TargetRule(TargetTableResult table, SimulationIssue issue)
    {
        var rule = RuleIndex(table, issue);
        var path = rule >= 0 ? $"rules[{rule}]" : issue.Column is { } column ? $"targets.{table.Table}.columns.{column}" : $"targets.{table.Table}";
        return Rule(new RuleFile(WorkspaceFile.Mapping, inputs.MappingYaml), path);
    }

    /// <summary>The mapping's rule on this table with the problem's code, or -1 when the problem is not a rule's.</summary>
    private int RuleIndex(TargetTableResult table, SimulationIssue issue) =>
        run.Mapping.Rules.FindIndex(r => r.On == table.Table && r.Code == issue.Code);

    /// <summary>The column a problem is about: the one it names, or the one column of its table a rule's assertion reads.</summary>
    private string? TargetColumn(TargetTableResult table, SimulationIssue issue)
    {
        var rule = RuleIndex(table, issue);
        if (issue.Column is not null || rule < 0)
        {
            return issue.Column;
        }

        var own = MappingReads.Of(run.Mapping.Rules[rule].Assert, run.Mapping).Where(name => !name.Contains('.', StringComparison.Ordinal)).ToList();
        return own.Count == 1 ? own[0] : null;
    }

    /// <summary>A file a rule is in: its role and its text.</summary>
    private sealed record RuleFile(string Role, string Yaml);

    private static RuleLink Rule(RuleFile file, string path) => new(file.Role, path, WorkspaceFile.LineOf(file.Yaml, path));

    /// <summary>Each aggregate's root row, by its row key, to the business key a person knows it by.</summary>
    private static Dictionary<string, string> Members(SimulationResult sources, SourceProfile profile)
    {
        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var set in sources.RecordSets.Where(s => profile.Files.TryGetValue(s.Key, out var f) && f.Key is not null))
        {
            var keyColumn = profile.Files[set.Key].Key!;
            foreach (var row in set.Rows.Where(r => r.RowKey == r.AggregateKey && r.Values.GetValueOrDefault(keyColumn) is not null))
            {
                members[row.RowKey] = Convert.ToString(row.Values[keyColumn], CultureInfo.InvariantCulture)!;
            }
        }

        return members;
    }
}

using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

internal sealed record RunInputs(OnboardingInputs Text, OnboardingDefinition Onboarding, OnboardingMapping Mapping, SourceProfile Profile, DateTimeOffset RanAt);

/// <summary>The outcomes of an onboarding's checks.</summary>
public sealed record CheckOutcomes(IReadOnlyList<ControlOutcome> Controls, IReadOnlyList<ReconcileOutcome> Reconciliations, IReadOnlyList<ExampleOutcome> Examples)
{
    public bool AllPassed => Controls.All(c => c.Reconciled) && Reconciliations.All(r => r.Reconciled) && Examples.All(e => e.Passed);
}

/// <summary>A versioned file a run used: its key, version and the hash of its exact text.</summary>
public sealed record UsedFile(string Key, int Version, string Hash);

/// <summary>One target table in a run: the rows it made, and how many would load.</summary>
public sealed record TargetCount(string Table, int Rows, int WouldLoad);

/// <summary>
/// The audit of one run. What ran it: the version of Wayfinder Exchange. What went in: the commit of the
/// workspace's repository the files came from, when they were in one, the onboarding, mapping and source profile (key, version, hash),
/// each extract file's hash. When. What came out: the source rows' status and counts, each target table's
/// rows, issues by code, overrides applied and any that could not be, and every check's outcome.
/// <see cref="Passed"/> when the extract was read, every override applied and every check held.
/// </summary>
public sealed record RunRecord(
    string Exchange,
    UsedFile Onboarding,
    UsedFile Mapping,
    UsedFile Source,
    IReadOnlyDictionary<string, string> Files,
    string ExtractHash,
    DateTimeOffset RanAt,
    BatchStatus Status,
    SimulationSummary SourceRows,
    IReadOnlyList<TargetCount> Targets,
    IReadOnlyDictionary<string, int> IssuesByCode,
    int OverridesApplied,
    IReadOnlyList<BlueprintDiagnostic> Problems,
    CheckOutcomes Checks,
    bool Passed)
{
    /// <summary>The commit of the workspace's repository the run's files were read from, when they were in one.</summary>
    public WorkspaceCommit? Commit { get; init; }

    /// <summary>What the run did against the new system's database, when it had one: the changes, the after-load checks, and whether it loaded.</summary>
    public TargetOutcome? Target { get; init; }

    public string ToJson() => OnboardingResult.Json(this);

    /// <summary>This record with what happened against the database; it passes only if that passed too.</summary>
    public RunRecord WithTarget(TargetOutcome target) => this with { Target = target, Passed = Passed && target.Passed };

    internal static RunRecord Of(
        RunInputs inputs, SourceRows sources, IReadOnlyList<TargetTally> targets, int overridesApplied,
        IReadOnlyList<BlueprintDiagnostic> problems, CheckOutcomes checks)
    {
        var issues = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var counts = sources.BatchIssues.GroupBy(issue => issue.Code).Select(g => KeyValuePair.Create(g.Key, g.Count()))
            .Concat(sources.RowIssueCounts).Concat(targets.SelectMany(t => t.IssueCounts));
        foreach (var (code, count) in counts)
        {
            issues[code] = issues.GetValueOrDefault(code) + count;
        }

        return new RunRecord(
            ExchangeVersion.Current,
            new UsedFile(inputs.Onboarding.Key, inputs.Onboarding.Version, WorkspaceYaml.Hash(inputs.Text.OnboardingYaml)),
            new UsedFile(inputs.Mapping.Key, inputs.Mapping.Version, WorkspaceYaml.Hash(inputs.Text.MappingYaml)),
            new UsedFile(inputs.Profile.Key, inputs.Profile.Version, WorkspaceYaml.Hash(inputs.Text.SourceYaml)),
            new SortedDictionary<string, string>(inputs.Text.Files.ToDictionary(f => f.Name, f => f.Hash), StringComparer.Ordinal),
            sources.SourceFileHash,
            inputs.RanAt,
            sources.Status,
            sources.Summary,
            [.. targets.Select(t => new TargetCount(t.Table, t.Rows, t.WouldLoad))],
            issues.ToDictionary(StringComparer.Ordinal),
            overridesApplied,
            problems,
            checks,
            sources.Status == BatchStatus.Completed && problems.Count == 0 && checks.AllPassed)
        {
            Commit = inputs.Text.Commit,
        };
    }
}

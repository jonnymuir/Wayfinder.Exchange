using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>How one after-load check came out: the value its query returned against the one expected.</summary>
public sealed record AfterLoadOutcome(string Name, decimal Expected, decimal? Actual, bool Passed, string? Problem = null);

/// <summary>
/// What a run did against the new system's database: what a load changes table by table, any problem the
/// database found, each after-load check, and whether it loaded. A dry run stages and checks everything,
/// then rolls back; a load commits only when the whole run passed.
/// </summary>
public sealed record TargetOutcome(
    string BatchId,
    IReadOnlyList<RecordSetDiff> Changes,
    IReadOnlyList<TargetProblem> Problems,
    IReadOnlyList<AfterLoadOutcome> AfterLoad,
    bool Loaded)
{
    public bool Passed => Problems.Count == 0 && AfterLoad.All(check => check.Passed);
}

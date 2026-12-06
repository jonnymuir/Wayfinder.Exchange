using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Onboarding;

internal sealed record RunInputs(OnboardingPackage Package, string PackageYaml, IReadOnlyList<ExtractFile> Files, DateTimeOffset RanAt);

/// <summary>One record set in a run: its rows in the extract, and how many records a load would write.</summary>
public sealed record RecordSetCount(string RecordSet, int Rows, int WouldLoad);

/// <summary>
/// The audit of one run: exactly what went in (package version and hash, blueprint hash, every file's
/// hash), what came out (status, counts, issues by code, overrides applied and any that could not be),
/// and how it reconciled. <see cref="Passed"/> when the batch completed, every override applied and
/// every control reconciled. Rows needing attention do not fail a run; the controls say whether what
/// would load is what the incumbent holds.
/// </summary>
public sealed record RunRecord(
    string PackageKey,
    int PackageVersion,
    string PackageHash,
    string BlueprintKey,
    int BlueprintVersion,
    string BlueprintHash,
    IReadOnlyDictionary<string, string> Files,
    string ExtractHash,
    DateTimeOffset RanAt,
    BatchStatus Status,
    SimulationSummary Summary,
    IReadOnlyList<RecordSetCount> RecordSets,
    IReadOnlyDictionary<string, int> IssuesByCode,
    int OverridesApplied,
    IReadOnlyList<BlueprintDiagnostic> PackageIssues,
    IReadOnlyList<ControlOutcome> Controls,
    bool Passed)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        NewLine = "\n",
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    internal static RunRecord Of(
        RunInputs inputs, SimulationResult result, CommitPlan plan, int overridesApplied,
        IReadOnlyList<BlueprintDiagnostic> problems, IReadOnlyList<ControlOutcome> controls)
    {
        var issues = result.BatchIssues.Concat(result.RecordSets.SelectMany(set => set.Rows.SelectMany(row => row.Issues)))
            .GroupBy(issue => issue.Code, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var sets = result.RecordSets.Select(set => new RecordSetCount(set.Key, set.Rows.Count, plan.Records.Count(r => r.RecordSet == set.Key)));
        return new RunRecord(
            inputs.Package.Key,
            inputs.Package.Version,
            MappingBlueprintYaml.Hash(inputs.PackageYaml),
            result.BlueprintKey,
            result.BlueprintVersion,
            result.BlueprintHash,
            new SortedDictionary<string, string>(inputs.Files.ToDictionary(f => f.Name, f => f.Snapshot.SourceFileHash), StringComparer.Ordinal),
            result.SourceFileHash,
            inputs.RanAt,
            result.Status,
            result.Summary,
            [.. sets],
            issues,
            overridesApplied,
            problems,
            controls,
            result.Status == BatchStatus.Completed && problems.Count == 0 && controls.All(c => c.Reconciled));
    }
}

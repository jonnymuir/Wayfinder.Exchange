using System.Text.Json;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// The run as a reviewer approves it: the Exchange version that ran it, the commit its files came from, and every
/// input by hash. Saved beside the onboarding as <c>approved-run.json</c>, it is what a load loads
/// (<c>run --load --expect</c>), and the workbench says whether the files have moved on from it since.
/// </summary>
public sealed record ApprovalView(
    string Exchange,
    WorkspaceCommit? Commit,
    IReadOnlyList<ApprovalInput> Inputs,
    string ApprovedFile,
    bool Approved,
    IReadOnlyList<InputChange> Differences,
    string? CannotApprove);

/// <summary>One input of a run: what it is, and the SHA-256 that names its exact bytes.</summary>
public sealed record ApprovalInput(string Name, string What, string Hash);

internal static class WorkbenchApproval
{
    public const string ApprovedFile = "approved-run.json";

    public static string PathFor(string onboardingPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(onboardingPath))!, ApprovedFile);

    public static ApprovalView Of(RunRecord record, bool sampled, string onboardingPath)
    {
        var approved = PathFor(onboardingPath);
        var exists = File.Exists(approved);
        return new ApprovalView(
            record.Exchange,
            record.Commit,
            [
                Used("onboarding", record.Onboarding),
                Used("mapping", record.Mapping),
                Used("source profile", record.Source),
                .. record.Files.Select(file => new ApprovalInput($"extract {file.Key}", "", file.Value)),
            ],
            ApprovedFile,
            exists,
            exists ? Differences(File.ReadAllText(approved), record) : [],
            CannotApprove(record, sampled));
    }

    private static ApprovalInput Used(string name, UsedFile file) => new(name, $"{file.Key} v{file.Version}", file.Hash);

    private static IReadOnlyList<InputChange> Differences(string approved, RunRecord record)
    {
        try
        {
            return RunComparison.InputsDiffer(approved, record.ToJson());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return [new InputChange(ApprovedFile, "not a run record", null)];
        }
    }

    private static string? CannotApprove(RunRecord record, bool sampled) =>
        sampled ? "This is a sample of a large extract. Approve a full run: wayfinder-exchange run --out runs/1, then commit runs/1/run.json as approved-run.json."
        : !record.Passed ? "The run did not pass, so there is nothing to approve yet."
        : null;
}

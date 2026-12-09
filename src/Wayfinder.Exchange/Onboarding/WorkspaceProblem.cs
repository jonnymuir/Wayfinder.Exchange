namespace Wayfinder.Exchange.Onboarding;

/// <summary>One problem a workspace check found, in a file relative to the workspace.</summary>
public sealed record WorkspaceProblem(string File, string Code, string Message);

/// <summary>What a workspace check looked at, and what it found.</summary>
public sealed record WorkspaceCheckResult(int Onboardings, int SourceProfiles, IReadOnlyList<WorkspaceProblem> Problems)
{
    public bool Passed => Problems.Count == 0;
}

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// <c>workspace.yaml</c>: marks a workspace's folder, and pins the version of Wayfinder Exchange its onboardings
/// are proved on. Moving to another version is a change to this file, reviewed like any other, and comparing a
/// run before and after shows what it changed.
/// </summary>
public sealed class WorkspaceDefinition
{
    public string? Title { get; set; }

    /// <summary>The version of Wayfinder Exchange the workspace runs on, exactly, such as <c>0.1.0</c>.</summary>
    public string? Exchange { get; set; }

    /// <summary>
    /// <c>synthetic</c> when the extract files kept in the workspace are made up, as in a worked example. Otherwise
    /// a workspace holds no data files, and <c>check</c> refuses any it finds.
    /// </summary>
    public string? Data { get; set; }

    public const string SyntheticData = "synthetic";
}

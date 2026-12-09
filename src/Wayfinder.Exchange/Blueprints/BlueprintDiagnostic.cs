namespace Wayfinder.Exchange.Blueprints;

/// <summary>One problem with a source profile, mapping or onboarding: a stable code, where it is, and what to do about it.</summary>
public sealed record BlueprintDiagnostic(string Code, string Path, string Message)
{
    /// <summary>Which of a workspace's files the problem is in, when that is known: <c>source</c>, <c>mapping</c> or <c>onboarding</c>.</summary>
    public string? File { get; init; }
}

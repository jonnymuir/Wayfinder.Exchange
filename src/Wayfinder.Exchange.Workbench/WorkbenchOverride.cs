using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>An override a person decided on in the workbench: the cell (file, business key, column), its value as the extract would hold it, why, and who decided.</summary>
public sealed record OverrideRequest(string File, string Key, string Column, string Value, string Reason, string By);

/// <summary>Adds an override to the onboarding's text as one more item of its <c>overrides</c>, leaving the rest of the file as it was.</summary>
internal static class WorkbenchOverride
{
    /// <summary>The onboarding's text with the override added, or the problem that stops it.</summary>
    public static (string? Yaml, BlueprintDiagnostic? Problem) Add(string onboardingYaml, OverrideRequest request, DateOnly today)
    {
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(onboardingYaml, "onboarding");
        if (Refusal(onboarding, request) is { } refused)
        {
            return (null, refused);
        }

        try
        {
            var yaml = YamlList.AppendItem(onboardingYaml, "overrides", Fields(request, today));
            return IsAdded(yaml, onboarding, request) ? (yaml, null) : (null, Refused("The override could not be added to the file as it is written; add it in the YAML view."));
        }
        catch (InvalidOperationException ex)
        {
            return (null, Refused(ex.Message));
        }
    }

    private static BlueprintDiagnostic? Refusal(OnboardingDefinition onboarding, OverrideRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || string.IsNullOrWhiteSpace(request.By))
        {
            return new BlueprintDiagnostic("OVERRIDE_REASON_MISSING", "overrides", "An override needs a reason and who decided it.");
        }

        return onboarding.Overrides.Exists(o => SameCell(o, request))
            ? new BlueprintDiagnostic("OVERRIDE_EXISTS", "overrides", $"{request.File} {request.Key} already has an override of {request.Column}; change it in the YAML view.")
            : null;
    }

    private static bool SameCell(PackageOverride existing, OverrideRequest request) =>
        (existing.File, existing.Key, existing.Column) == (request.File, request.Key, request.Column);

    private static (string Key, string Value)[] Fields(OverrideRequest request, DateOnly today) =>
    [
        ("file", request.File), ("key", request.Key), ("column", request.Column), ("value", request.Value),
        ("reason", request.Reason.Trim()), ("by", request.By.Trim()), ("on", today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
    ];

    /// <summary>The text reads back with exactly one more override, the one asked for, last.</summary>
    private static bool IsAdded(string yaml, OnboardingDefinition before, OverrideRequest request)
    {
        var after = WorkspaceYaml.Deserialize<OnboardingDefinition>(yaml, "onboarding").Overrides;
        return after.Count == before.Overrides.Count + 1 && SameCell(after[^1], request) && after[^1].Value == request.Value;
    }

    private static BlueprintDiagnostic Refused(string message) => new("OVERRIDE_REFUSED", "overrides", message);
}

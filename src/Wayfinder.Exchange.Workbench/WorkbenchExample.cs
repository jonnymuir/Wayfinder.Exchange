using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>Adds a worked example of a member to the onboarding's text, as one more item of its <c>examples</c>, leaving the rest of the file as it was.</summary>
internal static class WorkbenchExample
{
    /// <summary>The onboarding's text with the example added, or the problem that stops it.</summary>
    public static (string? Yaml, BlueprintDiagnostic? Problem) Add(OnboardingInputs inputs, OnboardingRun? run, string key, string name)
    {
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding");
        if (Refusal(onboarding, run, name) is { } refused)
        {
            return (null, refused);
        }

        var fields = new WorkbenchMember(run!, WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile")).Example(key, name.Trim());
        if (fields is null)
        {
            return (null, Problem("EXAMPLE_REFUSED", $"No member '{key}' loads, so there is nothing to show as the worked example."));
        }

        try
        {
            var yaml = YamlList.AppendItem(inputs.OnboardingYaml, "examples", fields);
            var after = WorkspaceYaml.Deserialize<OnboardingDefinition>(yaml, "onboarding").Examples;
            return after.Count == onboarding.Examples.Count + 1 && after[^1].Name == name.Trim()
                ? (yaml, null)
                : (null, Problem("EXAMPLE_REFUSED", "The example could not be added to the file as it is written; add it in the YAML view."));
        }
        catch (InvalidOperationException ex)
        {
            return (null, Problem("EXAMPLE_REFUSED", ex.Message));
        }
    }

    private static BlueprintDiagnostic? Refusal(OnboardingDefinition onboarding, OnboardingRun? run, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Problem("EXAMPLE_NAME_MISSING", "A worked example needs a name that says what it shows.");
        }

        if (onboarding.Examples.Exists(e => e.Name == name.Trim()))
        {
            return Problem("EXAMPLE_EXISTS", $"The onboarding already has an example called '{name.Trim()}'.");
        }

        return run is null ? Problem("EXAMPLE_REFUSED", "The onboarding does not run, so there is nothing to show yet.") : null;
    }

    private static BlueprintDiagnostic Problem(string code, string message) => new(code, "examples", message);
}

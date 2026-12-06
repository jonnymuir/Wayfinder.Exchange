using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Targets;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>The package was not valid against its blueprint; nothing ran.</summary>
public sealed class InvalidOnboardingPackageException(IReadOnlyList<BlueprintDiagnostic> diagnostics)
    : Exception($"The onboarding package has {diagnostics.Count} problems.")
{
    public IReadOnlyList<BlueprintDiagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>One run of a package: the full simulation, what a load would write, and the run record.</summary>
public sealed record OnboardingRun(SimulationResult Result, CommitPlan Plan, RunRecord Record);

/// <summary>
/// Runs an onboarding package over an extract, writing nothing: the extract's files become one snapshot,
/// the overrides are applied by business key, the blueprint maps and checks every row, and the records a
/// load would write are reconciled with the control totals. The same package, blueprint and extract
/// always give the same result.
/// </summary>
public static class OnboardingRunner
{
    /// <exception cref="InvalidMappingBlueprintException">The blueprint is not valid.</exception>
    /// <exception cref="InvalidOnboardingPackageException">The package is not valid against the blueprint.</exception>
    public static OnboardingRun Run(
        string packageYaml, string blueprintYaml, IReadOnlyList<ExtractFile> files, TimeProvider clock, CalculationFunctionRegistry? functions = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var package = OnboardingPackageYaml.Deserialize(packageYaml);
        var blueprint = MappingBlueprintYaml.Deserialize(blueprintYaml);
        var blueprintProblems = MappingBlueprintValidator.Validate(blueprint, functions);
        if (blueprintProblems.Count > 0)
        {
            throw new InvalidMappingBlueprintException(blueprintProblems);
        }

        var packageProblems = OnboardingPackageValidator.Validate(package, blueprint);
        if (packageProblems.Count > 0)
        {
            throw new InvalidOnboardingPackageException(packageProblems);
        }

        var extract = Extract.Combine(files);
        var runProblems = new List<BlueprintDiagnostic>();
        var corrections = Overrides.Resolve(package, blueprint, extract, runProblems);
        var result = BatchSimulator.Simulate(blueprintYaml, extract, functions, corrections);
        var plan = CommitPlan.From(blueprint, result);
        var record = RunRecord.Of(new RunInputs(package, packageYaml, files, clock.GetUtcNow()), result, plan, corrections.Count, runProblems, Controls.Reconcile(package.Controls, plan));
        return new OnboardingRun(result, plan, record);
    }
}

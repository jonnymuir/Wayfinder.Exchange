using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Targets;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>The onboarding did not fit its mapping or source profile; nothing ran.</summary>
public sealed class InvalidOnboardingException(IReadOnlyList<BlueprintDiagnostic> diagnostics)
    : Exception($"The onboarding has {diagnostics.Count} problems.")
{
    public IReadOnlyList<BlueprintDiagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>Everything a run produced: the source rows as read, and the target rows as a load would write them.</summary>
public sealed record OnboardingResult(string OnboardingKey, SimulationResult Sources, IReadOnlyList<TargetTableResult> Targets)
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

    internal static string Json<T>(T value) => JsonSerializer.Serialize(value, Options);
}

/// <summary>One run: the mapping and onboarding it ran, its result, what a load would write, and the run record.</summary>
public sealed record OnboardingRun(OnboardingMapping Mapping, OnboardingDefinition Onboarding, OnboardingResult Result, CommitPlan Plan, RunRecord Record);

/// <summary>
/// Runs an onboarding over its extract, writing nothing. The source profile reads and types every file,
/// overrides are applied by business key, the mapping fills the new system's tables and checks them, and
/// the onboarding's controls, reconciliations and examples are run over what a load would write. The same
/// three files and extract always give the same result.
/// </summary>
public static class OnboardingRunner
{
    /// <exception cref="InvalidMappingBlueprintException">The source profile is not valid.</exception>
    /// <exception cref="InvalidOnboardingException">The mapping or onboarding does not fit.</exception>
    /// <param name="schema">The new system's schema, read from its database: the mapping is checked against it, and every value against its column.</param>
    public static OnboardingRun Run(OnboardingInputs inputs, TimeProvider clock, CalculationFunctionRegistry? functions = null, DatabaseSchema? schema = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(clock);
        var (onboarding, mapping, profile, blueprint) = Parse(inputs, functions, schema);
        var extract = Extract.Combine(inputs.Files);
        var runProblems = new List<BlueprintDiagnostic>();
        var corrections = Overrides.Resolve(onboarding, blueprint, extract, runProblems);
        var sources = BatchSimulator.Simulate(blueprint, MappingBlueprintYaml.Hash(inputs.SourceYaml), extract, new BatchSimulator.RunOptions(functions, corrections));
        var runner = new ExpressionRunner(blueprint, functions);
        var targets = new TargetProjection(new OnboardingModel(profile, mapping, onboarding, schema), sources, runner).Project();
        var checks = new OnboardingChecks(onboarding, profile, sources, targets, runner);
        var record = RunRecord.Of(
            new RunInputs(inputs, onboarding, mapping, profile, clock.GetUtcNow()),
            sources, targets, corrections.Count, runProblems, new CheckOutcomes(checks.Controls(), checks.Reconciliations(), checks.Examples()));
        return new OnboardingRun(mapping, onboarding, new OnboardingResult(onboarding.Key, sources, targets), PlanOf(targets), record);
    }

    /// <summary>Reads the three files, compiles the source profile, and validates all three together.</summary>
    private static (OnboardingDefinition, OnboardingMapping, SourceProfile, MappingBlueprint) Parse(OnboardingInputs inputs, CalculationFunctionRegistry? functions, DatabaseSchema? schema)
    {
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding");
        var mapping = WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping");
        var profile = WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile");
        var blueprint = SourceCompiler.Compile(profile);
        var problems = MappingBlueprintValidator.Validate(blueprint, functions);
        if (problems.Count > 0)
        {
            throw new InvalidMappingBlueprintException(problems);
        }

        problems = [
            .. MappingValidator.Validate(new OnboardingModel(profile, mapping, onboarding)),
            .. OnboardingValidator.Validate(onboarding, profile, mapping),
            .. schema is null ? [] : SchemaValidator.Validate(mapping, schema),
        ];
        return problems.Count > 0 ? throw new InvalidOnboardingException(problems) : (onboarding, mapping, profile, blueprint);
    }

    /// <summary>The target rows that would load, table by table in write order, and how many aggregates are held.</summary>
    private static CommitPlan PlanOf(IReadOnlyList<TargetTableResult> targets) => new(
        [.. targets.SelectMany(t => t.Rows.Where(r => r.WouldLoad).Select(r => new PlannedRecord(t.Table, r.Key, r.Values, r.SourceRow, r.Corrections)))],
        targets.SelectMany(t => t.Rows).Where(r => r.Status == RowStatus.Held).Select(r => r.AggregateKey).Distinct().Count());
}

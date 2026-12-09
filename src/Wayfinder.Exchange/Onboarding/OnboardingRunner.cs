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
    internal static readonly JsonSerializerOptions Options = new()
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
/// One run of an extract of any size, its rows kept on disk while it is open rather than in memory: the mapping
/// and onboarding it ran, and the run record. The result is written out, and what a load would write is read
/// back, from those rows. Disposing it removes them.
/// </summary>
public sealed class OnboardingRunOnDisk : IDisposable
{
    private readonly OnboardingRunner.Parts _parts;

    internal OnboardingRunOnDisk(OnboardingRunner.Parts parts) => _parts = parts;

    public OnboardingMapping Mapping => _parts.Mapping;

    public OnboardingDefinition Onboarding => _parts.Onboarding;

    public RunRecord Record => _parts.Record;

    /// <summary>Writes the result, exactly as <see cref="OnboardingResult.ToJson"/> gives it, a row at a time.</summary>
    public void WriteResult(Stream stream) => ResultWriter.Write(stream, _parts.Onboarding.Key, _parts.Sources, _parts.Targets);

    /// <summary>The rows a load would write, read table by table as they are written.</summary>
    public PlanRecords Plan() => _parts.Targets.Planned();

    public void Dispose() => _parts.Dispose();
}

/// <summary>
/// Runs an onboarding over its extract, writing nothing. The source profile reads and types every file,
/// overrides are applied by business key, the mapping fills the new system's tables and checks them, and
/// the onboarding's controls, reconciliations and examples are run over what a load would write. The same
/// three files and extract always give the same result.
/// </summary>
public static class OnboardingRunner
{
    /// <exception cref="InvalidSourceProfileException">The source profile is not valid.</exception>
    /// <exception cref="InvalidOnboardingException">The mapping or onboarding does not fit.</exception>
    /// <param name="schema">The new system's schema, read from its database: the mapping is checked against it, and every value against its column.</param>
    public static OnboardingRun Run(OnboardingInputs inputs, TimeProvider clock, CalculationFunctionRegistry? functions = null, DatabaseSchema? schema = null)
    {
        using var parts = Execute(inputs, clock, new RunSettings(functions, schema), folder: null);
        return new OnboardingRun(parts.Mapping, parts.Onboarding, new OnboardingResult(parts.Onboarding.Key, parts.Sources.Materialise(), parts.Targets.Materialise()), parts.Targets.Plan(), parts.Record);
    }

    /// <summary>
    /// Runs an onboarding as <see cref="Run"/> does, keeping its rows on disk, so that an extract of any size is
    /// run holding only the keys other rows look up. It gives exactly the same result and run record.
    /// </summary>
    /// <exception cref="InvalidSourceProfileException">The source profile is not valid.</exception>
    /// <exception cref="InvalidOnboardingException">The mapping or onboarding does not fit.</exception>
    public static OnboardingRunOnDisk RunOnDisk(OnboardingInputs inputs, TimeProvider clock, CalculationFunctionRegistry? functions = null, DatabaseSchema? schema = null)
    {
        var folder = new SpillFolder();
        try
        {
            return new OnboardingRunOnDisk(Execute(inputs, clock, new RunSettings(functions, schema), folder));
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>The function packs and schema a run uses.</summary>
    private sealed record RunSettings(CalculationFunctionRegistry? Functions, DatabaseSchema? Schema);

    /// <summary>What a run made: the files it ran, its source and target rows, its record, and the folder keeping its rows, if any.</summary>
    internal sealed record Parts(OnboardingMapping Mapping, OnboardingDefinition Onboarding, SourceRows Sources, TargetRows Targets, RunRecord Record, SpillFolder? Folder) : IDisposable
    {
        public void Dispose()
        {
            Sources.Dispose();
            Targets.Dispose();
            Folder?.Dispose();
        }
    }

    private static Parts Execute(OnboardingInputs inputs, TimeProvider clock, RunSettings settings, SpillFolder? folder)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(clock);
        var (functions, schema) = (settings.Functions, settings.Schema);
        var (onboarding, mapping, profile, blueprint) = Parse(inputs, schema);
        var extract = new ExtractSheets(inputs.Files);
        var runProblems = new List<BlueprintDiagnostic>();
        var corrections = Overrides.Resolve(onboarding, blueprint, extract, runProblems);
        var sources = BatchSimulator.Run(blueprint, new BatchSimulator.Input(extract, WorkspaceYaml.Hash(inputs.SourceYaml), corrections), folder);
        var runner = new ExpressionRunner(blueprint, functions);
        var targets = new TargetProjection(new OnboardingModel(profile, mapping, onboarding, schema), sources, runner, folder).Project();
        var checks = new OnboardingChecks(onboarding, profile, sources, targets, runner);
        var record = RunRecord.Of(
            new RunInputs(inputs, onboarding, mapping, profile, clock.GetUtcNow()),
            sources, targets.Tally(), corrections.Count, runProblems, new CheckOutcomes(checks.Controls(), checks.Reconciliations(), checks.Examples()));
        return new Parts(mapping, onboarding, sources, targets, record, folder);
    }

    /// <summary>
    /// The problems with an onboarding's three files, found without reading its extract: the source profile, the
    /// mapping against it, and the onboarding against both. None when they fit.
    /// </summary>
    public static IReadOnlyList<BlueprintDiagnostic> Check(OnboardingInputs inputs)
    {
        try
        {
            Parse(inputs, schema: null);
            return [];
        }
        catch (InvalidSourceProfileException ex)
        {
            return ex.Diagnostics;
        }
        catch (InvalidOnboardingException ex)
        {
            return ex.Diagnostics;
        }
    }

    /// <summary>Reads the three files, compiles the source profile, and validates all three together.</summary>
    private static (OnboardingDefinition, OnboardingMapping, SourceProfile, MappingBlueprint) Parse(OnboardingInputs inputs, DatabaseSchema? schema)
    {
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding");
        var mapping = WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping");
        var profile = WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile");
        var blueprint = SourceCompiler.Compile(profile);
        var problems = In(WorkspaceFile.Source, MappingBlueprintValidator.Validate(blueprint));
        if (problems.Count > 0)
        {
            throw new InvalidSourceProfileException(problems);
        }

        problems = [
            .. In(WorkspaceFile.Mapping, MappingValidator.Validate(new OnboardingModel(profile, mapping, onboarding))),
            .. In(WorkspaceFile.Onboarding, OnboardingValidator.Validate(onboarding, profile, mapping)),
            .. schema is null ? [] : In(WorkspaceFile.Mapping, SchemaValidator.Validate(mapping, schema)),
        ];
        return problems.Count > 0 ? throw new InvalidOnboardingException(problems) : (onboarding, mapping, profile, blueprint);
    }

    private static List<BlueprintDiagnostic> In(string file, IEnumerable<BlueprintDiagnostic> problems) => [.. problems.Select(p => p with { File = file })];
}

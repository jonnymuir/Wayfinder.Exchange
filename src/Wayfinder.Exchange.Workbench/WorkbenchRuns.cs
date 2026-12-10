using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.SqlServer;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// Runs an onboarding as the workbench runs it: a large extract as a sample of its members, taken once and kept until
/// the extract, source profile or onboarding changes, and against the new system's schema when there is a connection.
/// </summary>
internal sealed class WorkbenchRuns(WorkbenchSettings settings, TimeProvider clock)
{
    private readonly ExtractSampleCache _samples = new();

    private string? Connection => settings.Connection;

    /// <summary>The onboarding run as the workbench runs it (a sample of a large extract), or null when it does not fit.</summary>
    public OnboardingRun? RunOf(OnboardingInputs inputs)
    {
        try
        {
            return OnboardingRunner.Run(_samples.For(inputs).Run, clock);
        }
        catch (Exception ex) when (ex is InvalidOnboardingException or InvalidSourceProfileException or WorkspaceYamlException)
        {
            return null;
        }
    }

    /// <summary>Problems with the mapping against the new system's schema, which can be fixed in the workbench itself.</summary>
    private static readonly HashSet<string> SchemaCodes = new(["TARGET_TABLE_NOT_IN_SCHEMA", "TARGET_COLUMN_NOT_IN_SCHEMA", "TARGET_REQUIRED_COLUMN_UNFILLED", "TARGET_ID_MISMATCH"], StringComparer.Ordinal);

    /// <summary>A view as built from a run, with the run's record and result when it ran and can be approved.</summary>
    public sealed record Built(WorkbenchView View, RunRecord? Record = null, OnboardingResult? Result = null);

    /// <summary>Runs the onboarding and builds its view, with the run's record when it ran.</summary>
    public Built Build(OnboardingInputs inputs)
    {
        DatabaseSchema? schema = null;
        var (run, sample) = _samples.For(inputs);
        try
        {
            schema = Connection is null ? null : OnboardingLoad.ReadSchema(Connection, WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping"));
            var result = OnboardingRunner.Run(run, clock, schema: schema);
            var view = WorkbenchSample.Of(WorkbenchViews.Of(inputs, result, schema), result.Record, sample);
            return new(view with { Approval = WorkbenchApproval.Of(result.Record, sample is not null, settings.OnboardingPath) }, result.Record, result.Result);
        }
        catch (InvalidOnboardingException ex) when (schema is not null && ex.Diagnostics.All(d => SchemaCodes.Contains(d.Code)))
        {
            // Only the schema disagrees, such as a required column nothing fills: run without it, so the
            // tables show and the problem can be fixed here, and list the problems above them.
            var result = OnboardingRunner.Run(run, clock);
            var view = WorkbenchSample.Of(WorkbenchViews.Of(inputs, result, schema), result.Record, sample);
            return new(view with { Onboarding = view.Onboarding with { Passed = false }, Problems = [.. ex.Diagnostics, .. view.Problems] });
        }
        catch (InvalidOnboardingException ex)
        {
            return new(WorkbenchViews.Invalid(inputs, ex.Diagnostics));
        }
        catch (InvalidSourceProfileException ex)
        {
            return new(WorkbenchViews.Invalid(inputs, ex.Diagnostics));
        }
        catch (WorkspaceYamlException ex)
        {
            return new(WorkbenchViews.Invalid(inputs, [WorkbenchFiles.Invalid(ex)]));
        }
    }
}

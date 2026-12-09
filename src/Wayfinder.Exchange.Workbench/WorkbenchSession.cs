using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.SqlServer;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// One onboarding open in the workbench. Every view re-reads the workspace from disk, so a change made in an
/// editor, by an agent or by git shows up. A column edit is applied to the mapping's text in memory and run;
/// it is written to the mapping file only if the onboarding still fits, changing that one value and nothing
/// else in the file. A large extract runs as a sample of its members, taken once and kept until the extract,
/// source profile or onboarding changes, so every view and preview takes a moment. The extract is read from the
/// settings' extract folder when one is given, or else from the extract folder beside the onboarding.
/// </summary>
public sealed class WorkbenchSession(WorkbenchSettings settings, TimeProvider clock)
{
    private string? Connection => settings.Connection;

    private readonly Lock _gate = new();
    private readonly ExtractSampleCache _samples = new();

    public WorkbenchView View()
    {
        lock (_gate)
        {
            return Build(Read()).View;
        }
    }

    /// <summary>
    /// Saves this run's record beside the onboarding as the approved run, which a load loads exactly. Only a full
    /// run that passed can be approved.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) Approve()
    {
        lock (_gate)
        {
            var (view, record) = Build(Read());
            if (record is null || view.Approval is not { CannotApprove: null })
            {
                return (null, [new BlueprintDiagnostic("APPROVAL_REFUSED", "", view.Approval?.CannotApprove ?? "The onboarding does not run, so there is nothing to approve yet.")]);
            }

            File.WriteAllText(WorkbenchApproval.PathFor(settings.OnboardingPath), record.ToJson() + "\n");
            return (view with { Approval = WorkbenchApproval.Of(record, sampled: false, settings.OnboardingPath) }, []);
        }
    }

    /// <summary>The onboarding as it is on disk now, with the commit its files came from when that can be read.</summary>
    private OnboardingInputs Read()
    {
        var inputs = Workspace.Load(settings.OnboardingPath, settings.ExtractFolder);
        return inputs with { Commit = settings.Commit?.Invoke(inputs.Paths) };
    }

    /// <returns>The new view when the change was written, or the problems that stopped it.</returns>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) SetColumn(TargetColumn column, string expression) =>
        Apply(column, yaml => YamlText.ReplaceValue(yaml, column.YamlPath, expression));

    /// <summary>Adds a column to a target table, after its last column.</summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) AddColumn(TargetColumn column, string expression) =>
        Apply(column, yaml => YamlText.AddValue(yaml, column.ColumnsPath, column.Column, expression));

    /// <summary>Removes a column from a target table.</summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) RemoveColumn(TargetColumn column) =>
        Apply(column, yaml => YamlText.RemoveValue(yaml, column.YamlPath));

    /// <summary>
    /// What the onboarding would give with a column filled by <paramref name="expression"/>, written nowhere: the
    /// workbench shows it while a person types. A column the mapping does not have yet is previewed as added.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) Preview(TargetColumn column, string expression) =>
        Apply(column, yaml => column.IsIn(yaml)
            ? YamlText.ReplaceValue(yaml, column.YamlPath, expression)
            : YamlText.AddValue(yaml, column.ColumnsPath, column.Column, expression), write: false);

    /// <summary>Applies an edit to the mapping's text, runs it, and writes it only if the onboarding still fits (and only when asked to).</summary>
    private (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) Apply(TargetColumn column, Func<string, string> edit, bool write = true)
    {
        lock (_gate)
        {
            var inputs = Read();
            string changed;
            try
            {
                changed = edit(inputs.MappingYaml);
            }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
            {
                return (null, [new BlueprintDiagnostic(ex is KeyNotFoundException ? "COLUMN_NOT_FOUND" : "COLUMN_EDIT_REFUSED", column.ToString(), ex.Message)]);
            }

            var view = Build(inputs with { MappingYaml = changed }).View;
            if (view.Tables.Count == 0)
            {
                return (null, view.Problems);
            }

            if (write)
            {
                File.WriteAllText(inputs.MappingPath!, changed);
            }

            return (view, []);
        }
    }

    /// <summary>Problems with the mapping against the new system's schema, which can be fixed in the workbench itself.</summary>
    private static readonly HashSet<string> SchemaCodes = new(["TARGET_TABLE_NOT_IN_SCHEMA", "TARGET_COLUMN_NOT_IN_SCHEMA", "TARGET_REQUIRED_COLUMN_UNFILLED", "TARGET_ID_MISMATCH"], StringComparer.Ordinal);

    /// <summary>Runs the onboarding and builds its view, with the run's record when it ran.</summary>
    private (WorkbenchView View, RunRecord? Record) Build(OnboardingInputs inputs)
    {
        DatabaseSchema? schema = null;
        var (run, sample) = _samples.For(inputs);
        try
        {
            schema = Connection is null ? null : OnboardingLoad.ReadSchema(Connection, WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping"));
            var result = OnboardingRunner.Run(run, clock, schema: schema);
            var view = WorkbenchSample.Of(WorkbenchViews.Of(inputs, result, schema), result.Record, sample);
            return (view with { Approval = WorkbenchApproval.Of(result.Record, sample is not null, settings.OnboardingPath) }, result.Record);
        }
        catch (InvalidOnboardingException ex) when (schema is not null && ex.Diagnostics.All(d => SchemaCodes.Contains(d.Code)))
        {
            // Only the schema disagrees, such as a required column nothing fills: run without it, so the
            // tables show and the problem can be fixed here, and list the problems above them.
            var result = OnboardingRunner.Run(run, clock);
            var view = WorkbenchSample.Of(WorkbenchViews.Of(inputs, result, schema), result.Record, sample);
            return (view with { Onboarding = view.Onboarding with { Passed = false }, Problems = [.. ex.Diagnostics, .. view.Problems] }, null);
        }
        catch (InvalidOnboardingException ex)
        {
            return (WorkbenchViews.Invalid(inputs, ex.Diagnostics), null);
        }
        catch (InvalidSourceProfileException ex)
        {
            return (WorkbenchViews.Invalid(inputs, ex.Diagnostics), null);
        }
        catch (WorkspaceYamlException ex)
        {
            return (WorkbenchViews.Invalid(inputs, [new BlueprintDiagnostic("YAML_INVALID", "", ex.Message)]), null);
        }
    }
}

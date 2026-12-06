using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.SqlServer;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// One onboarding open in the workbench. Every view re-reads the workspace from disk, so a change made in an
/// editor, by an agent or by git shows up. A column edit is applied to the mapping's text in memory and run;
/// it is written to the mapping file only if the onboarding still fits, changing that one value and nothing
/// else in the file.
/// </summary>
public sealed class WorkbenchSession(string onboardingPath, string? connection, TimeProvider clock)
{
    private readonly Lock _gate = new();

    public WorkbenchView View()
    {
        lock (_gate)
        {
            return Build(Workspace.Load(onboardingPath));
        }
    }

    /// <returns>The new view when the change was written, or the problems that stopped it.</returns>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) SetColumn(string table, string column, string expression)
    {
        lock (_gate)
        {
            var inputs = Workspace.Load(onboardingPath);
            string changed;
            try
            {
                changed = YamlText.ReplaceValue(inputs.MappingYaml, ["targets", table, "columns", column], expression);
            }
            catch (KeyNotFoundException ex)
            {
                return (null, [new BlueprintDiagnostic("COLUMN_NOT_FOUND", $"targets.{table}.columns.{column}", ex.Message)]);
            }

            var view = Build(inputs with { MappingYaml = changed });
            if (view.Tables.Count == 0)
            {
                return (null, view.Problems);
            }

            File.WriteAllText(inputs.MappingPath!, changed);
            return (view, []);
        }
    }

    private WorkbenchView Build(OnboardingInputs inputs)
    {
        try
        {
            var schema = connection is null ? null : OnboardingLoad.ReadSchema(connection, WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping"));
            return WorkbenchViews.Of(inputs, OnboardingRunner.Run(inputs, clock, schema: schema), schema);
        }
        catch (InvalidOnboardingException ex)
        {
            return WorkbenchViews.Invalid(inputs, ex.Diagnostics);
        }
        catch (InvalidMappingBlueprintException ex)
        {
            return WorkbenchViews.Invalid(inputs, ex.Diagnostics);
        }
        catch (MappingBlueprintYamlException ex)
        {
            return WorkbenchViews.Invalid(inputs, [new BlueprintDiagnostic("YAML_INVALID", "", ex.Message)]);
        }
    }
}

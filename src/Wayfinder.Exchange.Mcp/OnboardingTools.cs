using System.ComponentModel;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Profiling;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Mcp;

/// <summary>A workspace file a tool wrote.</summary>
public sealed record WrittenFile(string Written);

/// <summary>A row that would not load, as an agent sees it: where it is and the codes, and the messages only when raw values are allowed.</summary>
public sealed record NotLoading(string Table, string SourceRow, IReadOnlyList<string> Codes, IReadOnlyList<string>? Messages);

/// <summary>
/// MCP tools for authoring an onboarding in the host's workspace, the same work a person does in the mapping
/// workbench: profile the extract and see how its files join, read and write the source profile, mapping and
/// onboarding, run it, and change what fills a column. Values are masked unless the agent asks for raw values
/// and the host allows them.
/// </summary>
[McpServerToolType]
public static class OnboardingTools
{
    private const int MaxNotLoading = 50;

    [McpServerTool(Name = "profile_extract")]
    [Description("Profile every file of an onboarding's extract (each column's kinds of value, fill, distinct count and masked samples) and suggest how the files join: a column whose values are found in another file's unique, complete column is very likely a reference to it. Works before a mapping exists. Read exchange-docs://onboarding first.")]
    public static object ProfileExtract(
        IOptions<ExchangeMcpOptions> options,
        [Description("The onboarding file, relative to the workspace, such as onboardings/juggling-club/onboarding.yaml.")] string onboarding,
        [Description("Ask for raw values instead of masked ones; the host may refuse.")] bool includeRawValues = false) =>
        InWorkspace(options.Value, onboarding, path => Profile(path, mask: !SampleFiles.ShowRaw(includeRawValues, options.Value)));

    private static object Profile(string path, bool mask)
    {
        var files = Workspace.LoadExtract(path);
        return new
        {
            Files = files.Select(f => new { f.Name, Profile = SourceProfiler.Profile(f.Snapshot, mask).Sheets[0] }),
            Joins = JoinSuggestions.Find(files),
            ValuesMasked = mask,
        };
    }

    [McpServerTool(Name = "read_workspace_file")]
    [Description("Read a YAML file of the workspace: a source profile, a mapping or an onboarding.")]
    public static object ReadWorkspaceFile(IOptions<ExchangeMcpOptions> options, [Description("The file, relative to the workspace.")] string path) =>
        InWorkspace(options.Value, path, full => File.Exists(full) ? File.ReadAllText(full) : (object)new ToolProblem("NOT_FOUND", $"The workspace has no file '{path}'."));

    [McpServerTool(Name = "write_workspace_file")]
    [Description("Write a source profile, mapping or onboarding (a .yaml file) in the workspace, creating its folder. The text must be well-formed YAML. Run the onboarding afterwards to see whether it fits.")]
    public static object WriteWorkspaceFile(
        IOptions<ExchangeMcpOptions> options,
        [Description("The file, relative to the workspace, ending .yaml.")] string path,
        [Description("The whole file's YAML.")] string yaml) =>
        InWorkspace(options.Value, path, full => Write(full, path, yaml));

    private static object Write(string full, string path, string yaml)
    {
        if (!full.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ToolProblem("NOT_YAML", "Only .yaml files can be written; an extract is never changed.");
        }

        WorkspaceYaml.Deserialize<Dictionary<string, object>>(yaml, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, yaml);
        return new WrittenFile(path);
    }

    [McpServerTool(Name = "run_onboarding")]
    [Description("Run an onboarding over its extract, writing nothing to the new system: the run record (each table's counts, issues by code, overrides, every control, reconciliation and example) and the rows that would not load. Every problem that stops it running comes back with its code and path.")]
    public static object RunOnboarding(
        IOptions<ExchangeMcpOptions> options,
        [Description("The onboarding file, relative to the workspace.")] string onboarding,
        [Description("Ask for raw values instead of masked ones; the host may refuse.")] bool includeRawValues = false) =>
        InWorkspace(options.Value, onboarding, path => Report(OnboardingRunner.Run(Workspace.Load(path), TimeProvider.System), SampleFiles.ShowRaw(includeRawValues, options.Value)));

    [McpServerTool(Name = "set_target_column")]
    [Description("Change what fills one column of a target table, in the onboarding's mapping, and run it again. The change is written only if the onboarding still fits, and changes that one value of the mapping file and nothing else.")]
    public static object SetTargetColumn(
        IOptions<ExchangeMcpOptions> options,
        [Description("The onboarding file, relative to the workspace.")] string onboarding,
        [Description("The target table.")] string table,
        [Description("The column, which must already be in the mapping.")] string column,
        [Description("The calculation expression, or a reference such as people(memberNo).")] string expression) =>
        InWorkspace(options.Value, onboarding, path => Edit(path, yaml => YamlText.ReplaceValue(yaml, ["targets", table, "columns", column], expression)));

    [McpServerTool(Name = "add_target_column")]
    [Description("Add a column to a target table in the onboarding's mapping, after its last column, and run it again. Written only if the onboarding still fits.")]
    public static object AddTargetColumn(
        IOptions<ExchangeMcpOptions> options,
        [Description("The onboarding file, relative to the workspace.")] string onboarding,
        [Description("The target table.")] string table,
        [Description("The new column, as the new system names it.")] string column,
        [Description("The calculation expression, or a reference such as people(memberNo).")] string expression) =>
        InWorkspace(options.Value, onboarding, path => Edit(path, yaml => YamlText.AddValue(yaml, ["targets", table, "columns"], column, expression)));

    [McpServerTool(Name = "remove_target_column")]
    [Description("Remove a column from a target table in the onboarding's mapping, and run it again. Written only if the onboarding still fits.")]
    public static object RemoveTargetColumn(
        IOptions<ExchangeMcpOptions> options,
        [Description("The onboarding file, relative to the workspace.")] string onboarding,
        [Description("The target table.")] string table,
        [Description("The column to remove.")] string column) =>
        InWorkspace(options.Value, onboarding, path => Edit(path, yaml => YamlText.RemoveValue(yaml, ["targets", table, "columns", column])));

    /// <summary>Applies an edit to the mapping's text, runs it, and writes it only if it still fits (a run that does not fit throws before the write).</summary>
    private static object Edit(string path, Func<string, string> edit)
    {
        var inputs = Workspace.Load(path);
        var changed = edit(inputs.MappingYaml);
        var report = Report(OnboardingRunner.Run(inputs with { MappingYaml = changed }, TimeProvider.System), raw: false);
        File.WriteAllText(inputs.MappingPath!, changed);
        return report;
    }

    private static object Report(OnboardingRun run, bool raw)
    {
        var record = raw ? run.Record : run.Record with { Checks = MaskExamples(run.Record.Checks) };
        var notLoading = run.Result.Targets.SelectMany(t => t.Rows.Where(r => r.Status == RowStatus.Error)
            .Select(r => new NotLoading(t.Table, r.SourceRow, [.. r.Issues.Select(i => i.Code)], raw ? [.. r.Issues.Select(i => i.Message)] : null)))
            .Concat(run.Result.Sources.RecordSets.SelectMany(s => s.Rows.Where(r => r.Status == RowStatus.Error)
                .Select(r => new NotLoading($"{s.Key} (extract)", r.RowKey, [.. r.Issues.Select(i => i.Code)], raw ? [.. r.Issues.Select(i => i.Message)] : null))))
            .ToList();
        return new { Record = record, NotLoading = notLoading.Take(MaxNotLoading), MoreNotLoading = Math.Max(0, notLoading.Count - MaxNotLoading), ValuesMasked = !raw };
    }

    private static CheckOutcomes MaskExamples(CheckOutcomes checks) => checks with
    {
        Examples = [.. checks.Examples.Select(e => e with { Mismatches = [.. e.Mismatches.Select(m => m with { Expected = ValueMask.Mask(m.Expected), Actual = m.Actual is null ? null : ValueMask.Mask(m.Actual) })] })],
    };

    /// <summary>Runs a tool against a path inside the host's workspace, turning every expected failure into a problem the agent can act on.</summary>
    internal static object InWorkspace(ExchangeMcpOptions options, string relative, Func<string, object> tool)
    {
        if (options.WorkspaceRoot is not { } root)
        {
            return new ToolProblem("NO_WORKSPACE", "This host has no onboarding workspace.");
        }

        try
        {
            return tool(WorkspacePaths.Inside(new DirectoryInfo(root), relative));
        }
        catch (SourceReadException ex)
        {
            return new ToolProblem(ex.Code, ex.Message);
        }
        catch (InvalidOnboardingException ex)
        {
            return ex.Diagnostics;
        }
        catch (InvalidMappingBlueprintException ex)
        {
            return ex.Diagnostics;
        }
        catch (Exception ex) when (ex is MappingBlueprintYamlException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            return new ToolProblem(ex switch
            {
                KeyNotFoundException => "COLUMN_NOT_FOUND",
                InvalidOperationException => "COLUMN_EDIT_REFUSED",
                IOException => "NOT_FOUND",
                _ => "INVALID_YAML",
            }, ex.Message);
        }
    }
}

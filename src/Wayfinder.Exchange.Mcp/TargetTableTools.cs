using System.ComponentModel;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Targets;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Mcp;

/// <summary>One name a column's expression can use: a source field, a parent file's field, a constant or a reference.</summary>
public sealed record NameToUse(string Name, string Kind, string Detail);

/// <summary>A calculation function, as an agent calls it.</summary>
public sealed record FunctionToUse(string Signature, string Description);

/// <summary>A target table as an agent needs it to write or fix a column: what fills it now, and everything it could be filled from.</summary>
public sealed record TargetTableDescription(
    string Table,
    string From,
    string Key,
    IReadOnlyDictionary<string, string> Columns,
    IReadOnlyList<NameToUse> Names,
    IReadOnlyList<FunctionToUse> Functions,
    string Language);

/// <summary>
/// What an agent needs to write a column without guessing: the new system's tables, and the same names and
/// functions the mapping workbench offers a person as completions.
/// </summary>
[McpServerToolType]
public static class TargetTableTools
{
    [McpServerTool(Name = "inspect_target_schema")]
    [Description("List the new system's tables and columns, with each column's type and whether it must have a value, so a mapping's target tables and columns can fit them.")]
    public static async Task<object> InspectTargetSchema(IServiceProvider services, CancellationToken ct) =>
        services.GetService(typeof(ITargetSchemaProvider)) is ITargetSchemaProvider schema
            ? await schema.GetTablesAsync(ct)
            : new ToolProblem("NO_TARGET_SCHEMA", "This host has not described the new system's schema.");

    [McpServerTool(Name = "describe_target_table")]
    [Description("Describe one target table of an onboarding's mapping: what fills each column now, every name a column's expression can use (the source row's fields, fields of the file it belongs to as members.firstName, the onboarding's constants, and references to other tables' rows such as people(memberNo)), and every calculation function with its arguments. Call it before writing or changing a column.")]
    public static object DescribeTargetTable(
        IOptions<ExchangeMcpOptions> options,
        [Description("The onboarding file, relative to the workspace.")] string onboarding,
        [Description("The target table, as the mapping names it.")] string table) =>
        OnboardingTools.InWorkspace(options.Value, onboarding, path => Describe(Workspace.Load(path, options.Value.ExtractFolder), table));

    private static object Describe(OnboardingInputs inputs, string table)
    {
        var mapping = WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping");
        if (!mapping.Targets.TryGetValue(table, out var target))
        {
            return new ToolProblem("UNKNOWN_TABLE", $"The mapping has no target table '{table}'. It has: {string.Join(", ", mapping.Targets.Keys)}.");
        }

        var names = ColumnChoices.For(
            table,
            WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile"),
            mapping,
            WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding"));
        return new TargetTableDescription(
            table,
            target.From,
            target.Key,
            target.Columns,
            [.. names.Select(name => new NameToUse(name.Name, name.Kind.ToString(), name.Detail))],
            [.. CalculationFunctionRegistry.Core.Catalog().Select(function => new FunctionToUse(Signature(function), function.Description))],
            "Expressions are the Wayfinder calculation language: read exchange-docs://calculation-language for its grammar. Quote a literal text value: \"'Active'\".");
    }

    /// <summary><c>round(x, [places])</c>: optional arguments in brackets, and <c>...</c> when it takes any number.</summary>
    internal static string Signature(CalculationFunctionDescriptor function)
    {
        var arguments = function.Parameters.Select((name, index) => index < function.MinArguments ? name : $"[{name}]").ToList();
        if (function.MaxArguments is null)
        {
            arguments.Add("...");
        }

        return $"{function.Name}({string.Join(", ", arguments)})";
    }
}

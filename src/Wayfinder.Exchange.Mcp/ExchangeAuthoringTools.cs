using System.ComponentModel;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Profiling;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Mcp;

/// <summary>A tool's answer when it could not do what was asked: a stable code and what to do.</summary>
public sealed record ToolProblem(string Code, string Message);

/// <summary>
/// MCP tools for authoring a mapping blueprint against a sample file: profile the file, read the target
/// schema, validate and simulate a draft, and save it. Values in files are masked unless the agent asks
/// for raw values and the host allows them.
/// </summary>
[McpServerToolType]
public static class ExchangeAuthoringTools
{
    [McpServerTool(Name = "profile_file")]
    [Description("Profile a sample file (CSV, TSV or .xlsx, sent as base64): each sheet's first rows, the row most likely to hold the headers, and per column the filled count, the kinds its values read as, distinct count, longest value and samples. Values are masked (digits as 9, letters as A or a) unless includeRawValues is true and the host allows it.")]
    public static object ProfileFile(
        IOptions<ExchangeMcpOptions> options,
        [Description("The file's name, including its extension.")] string fileName,
        [Description("The file's bytes, base64-encoded.")] string contentBase64,
        [Description("Ask for raw values instead of masked ones; the host may refuse.")] bool includeRawValues = false)
    {
        try
        {
            var snapshot = SampleFiles.Read(fileName, contentBase64, options.Value);
            return SourceProfiler.Profile(snapshot, maskValues: !SampleFiles.ShowRaw(includeRawValues, options.Value));
        }
        catch (SourceReadException ex)
        {
            return new ToolProblem(ex.Code, ex.Message);
        }
    }

    [McpServerTool(Name = "inspect_target_schema")]
    [Description("List the target's tables and columns, so a blueprint's record sets and column keys can map onto them.")]
    public static async Task<object> InspectTargetSchema(IServiceProvider services, CancellationToken ct) =>
        services.GetService(typeof(ITargetSchemaProvider)) is ITargetSchemaProvider schema
            ? await schema.GetTablesAsync(ct)
            : new ToolProblem("NO_TARGET_SCHEMA", "This host has not described a target schema.");

    [McpServerTool(Name = "validate_mapping_blueprint")]
    [Description("Validate a mapping blueprint's YAML. Returns every problem at once, each with a code, a path and what to do; an empty list means it is valid. Read exchange-docs://mapping-blueprints for the format and every code.")]
    public static object ValidateMappingBlueprint([Description("The blueprint's YAML.")] string yaml)
    {
        try
        {
            return MappingBlueprintValidator.Validate(MappingBlueprintYaml.Deserialize(yaml));
        }
        catch (MappingBlueprintYamlException ex)
        {
            return new ToolProblem("INVALID_YAML", ex.Message);
        }
    }

    [McpServerTool(Name = "simulate_mapping_blueprint")]
    [Description("Run a mapping blueprint over a sample file without writing anything: the batch status, a summary, problems with the file as a whole, and every row's issues with their cells. Raw values are masked unless includeRawValues is true and the host allows it. Validate first: an invalid blueprint is reported, not run.")]
    public static object SimulateMappingBlueprint(
        IOptions<ExchangeMcpOptions> options,
        [Description("The blueprint's YAML.")] string yaml,
        [Description("The sample file's name, including its extension.")] string fileName,
        [Description("The sample file's bytes, base64-encoded.")] string contentBase64,
        [Description("Ask for raw values instead of masked ones; the host may refuse.")] bool includeRawValues = false)
    {
        try
        {
            var result = BatchSimulator.Simulate(yaml, SampleFiles.Read(fileName, contentBase64, options.Value));
            return SimulationReport.From(result, maskValues: !SampleFiles.ShowRaw(includeRawValues, options.Value));
        }
        catch (InvalidMappingBlueprintException ex)
        {
            return ex.Diagnostics;
        }
        catch (Exception ex) when (ex is MappingBlueprintYamlException or SourceReadException)
        {
            return new ToolProblem(ex is SourceReadException read ? read.Code : "INVALID_YAML", ex.Message);
        }
    }

    [McpServerTool(Name = "list_mapping_blueprints")]
    [Description("List the host's saved mapping blueprints: key, version and title.")]
    public static async Task<object> ListMappingBlueprints(IMappingBlueprintStore store, CancellationToken ct) =>
        (await store.ListAsync(ct)).Select(b => new { b.Key, b.Version, b.Title }).ToList();

    [McpServerTool(Name = "read_mapping_blueprint")]
    [Description("Read a saved mapping blueprint's YAML by its key.")]
    public static async Task<object> ReadMappingBlueprint(IMappingBlueprintStore store, [Description("The blueprint's key.")] string key, CancellationToken ct) =>
        await store.ReadAsync(key, ct) is { } blueprint ? blueprint.Yaml : new ToolProblem("NOT_FOUND", $"No mapping blueprint is called '{key}'.");

    [McpServerTool(Name = "save_mapping_blueprint")]
    [Description("Save a mapping blueprint. It must validate, and its version must be higher than any saved version of the same key, so a published version never changes. Returns the problems when it cannot be saved.")]
    public static async Task<object> SaveMappingBlueprint(IMappingBlueprintStore store, [Description("The blueprint's YAML.")] string yaml, CancellationToken ct)
    {
        var validation = ValidateMappingBlueprint(yaml);
        if (validation is not IReadOnlyList<BlueprintDiagnostic> { Count: 0 })
        {
            return validation;
        }

        var blueprint = MappingBlueprintYaml.Deserialize(yaml);
        var refused = await store.SaveAsync(new StoredMappingBlueprint(blueprint.Key, blueprint.Version, blueprint.Title, yaml), ct);
        return refused is null ? new { Saved = blueprint.Key, blueprint.Version } : new ToolProblem("VERSION_NOT_HIGHER", refused);
    }
}

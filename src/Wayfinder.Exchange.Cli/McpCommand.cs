using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wayfinder.Exchange.Mcp;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.SqlServer;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange mcp workspace</c>: serves the MCP authoring tools over standard input and output, for
/// an agent's host to start. Nothing listens on the network; the host that started it is its only caller.
/// <c>--extract</c> is the extract's folder when it is kept outside the workspace. <c>--target-env</c> names the
/// environment variable holding the new system's connection string, and <c>--tables</c> the tables the agent may
/// see. Values are masked unless <c>--allow-raw-values</c> is given, which is the operator's choice, not the agent's.
/// </summary>
internal static class McpCommand
{
    public sealed record Options(string? Extract, string? TargetVariable, IReadOnlyList<string> Tables, bool AllowRawValues);

    public static Options? Parse(IReadOnlyList<string> args)
    {
        if (CommandOptions.Parse(args, ["--extract", "--target-env", "--tables"], ["--allow-raw-values"]) is not { } values)
        {
            return null;
        }

        var tables = values.GetValueOrDefault("--tables")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        var options = new Options(values.GetValueOrDefault("--extract"), values.GetValueOrDefault("--target-env"), tables, values.ContainsKey("--allow-raw-values"));
        return (options.TargetVariable is null) == (options.Tables.Count == 0) ? options : null;
    }

    public static int Run(string workspace, Options options, TextWriter stderr)
    {
        var root = Path.GetFullPath(workspace);
        Workspace.Check(root);
        var connection = options.TargetVariable is { } variable ? Environment.GetEnvironmentVariable(variable) : null;
        if (options.TargetVariable is not null && string.IsNullOrWhiteSpace(connection))
        {
            stderr.WriteLine($"The environment variable {options.TargetVariable} holds no connection string.");
            return CliApp.Failed;
        }

        var builder = Host.CreateEmptyApplicationBuilder(settings: null);
        builder.Services.AddExchangeMcpStdio(mcp =>
            (mcp.WorkspaceRoot, mcp.ExtractFolder, mcp.AllowRawValues) = (root, options.Extract is { } extract ? Path.GetFullPath(extract) : null, options.AllowRawValues));
        if (connection is not null)
        {
            builder.Services.AddSingleton<ITargetSchemaProvider>(new SqlServerTargetSchema(connection, options.Tables));
        }

        builder.Build().Run();
        return CliApp.Ok;
    }
}

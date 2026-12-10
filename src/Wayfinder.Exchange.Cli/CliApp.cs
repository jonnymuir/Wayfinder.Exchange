using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// The <c>wayfinder-exchange</c> command line. Exit codes: 0 when the command did what was asked, 1 when an
/// onboarding did not pass, could not be read or would not load, 2 for a usage mistake.
/// </summary>
public static class CliApp
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Usage = 2;

    private const string UsageText = """
        Usage:
          wayfinder-exchange init <folder> [--title <title>]
          wayfinder-exchange run <onboarding.yaml> [--extract <folder>] [--out <folder>] [--target-env <VARIABLE>] [--load] [--expect <run.json>]
          wayfinder-exchange check <workspace folder>
          wayfinder-exchange compare <run folder> <run folder> [--out <comparison.json>]
          wayfinder-exchange workbench <onboarding.yaml> [--extract <folder>] [--port <port>] [--target-env <VARIABLE>]
          wayfinder-exchange mcp <workspace folder> [--extract <folder>] [--target-env <VARIABLE> --tables <table,table>] [--allow-raw-values]
        """;

    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (args.Any(arg => arg is "--help" or "-h") || args is ["help"])
        {
            stdout.WriteLine(UsageText);
            return Ok;
        }

        try
        {
            return Dispatch(args, new Streams(stdout, stderr), clock ?? TimeProvider.System) ?? WriteUsage(stderr);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            var code = ex is SourceReadException read ? $"{read.Code}: " : "";
            stderr.WriteLine($"{code}{ex.Message}");
            return Failed;
        }
    }

    /// <summary>Where a command writes: its report, and its problems when stdout carries something else.</summary>
    private sealed record Streams(TextWriter Out, TextWriter Error);

    /// <summary>Runs the command the arguments name, or null when they name none or give an option where a file or folder goes.</summary>
    private static int? Dispatch(IReadOnlyList<string> args, Streams streams, TimeProvider clock)
    {
        if (args.Count > 1 && args[1].StartsWith('-'))
        {
            return null;
        }

        var (rest, stdout) = (args.Skip(2).ToList(), streams.Out);
        return args switch
        {
            ["compare", var before, var after] => CompareCommand.Run(before, after, null, stdout),
            ["compare", var before, var after, "--out", var output] => CompareCommand.Run(before, after, output, stdout),
            ["workbench", var onboarding, ..] when WorkbenchCommand.Parse(rest) is { } options => WorkbenchCommand.Run(onboarding, options, stdout),
            ["run", var onboarding, ..] when RunOptions.Parse(rest) is { } parsed => RunCommand.Run(onboarding, parsed, stdout, clock),
            ["check", var workspace] => CheckCommand.Run(workspace, stdout),
            ["init", var folder] => InitCommand.Run(folder, null, stdout),
            ["init", var folder, "--title", var title] => InitCommand.Run(folder, title, stdout),
            ["mcp", var workspace, ..] when McpCommand.Parse(rest) is { } options => McpCommand.Run(workspace, options, streams.Error),
            _ => null,
        };
    }

    /// <summary>A file that could not be read or is not well formed: reported, not thrown.</summary>
    private static bool IsUnreadable(Exception ex) => ex is WorkspaceYamlException or SourceReadException or IOException or UnauthorizedAccessException;

    private static int WriteUsage(TextWriter stderr)
    {
        stderr.WriteLine(UsageText);
        return Usage;
    }
}

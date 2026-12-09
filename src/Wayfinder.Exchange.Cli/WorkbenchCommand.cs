using System.Globalization;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange workbench onboarding.yaml</c>: opens the mapping workbench on this machine. With
/// <c>--target-env</c> it also checks the mapping and every value against the new system's schema. With
/// <c>--extract</c> it reads the extract from that folder instead of the one beside the onboarding.
/// </summary>
internal static class WorkbenchCommand
{
    public sealed record Options(int Port, string? TargetVariable, string? Extract = null);

    private const int DefaultPort = 5190;

    public static Options? Parse(IReadOnlyList<string> args)
    {
        if (CommandOptions.Parse(args, ["--port", "--target-env", "--extract"], []) is not { } values)
        {
            return null;
        }

        var port = DefaultPort;
        if (values.GetValueOrDefault("--port") is { } given && !int.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out port))
        {
            return null;
        }

        return new Options(port, values.GetValueOrDefault("--target-env"), values.GetValueOrDefault("--extract"));
    }

    public static int Run(string onboardingPath, Options options, TextWriter stdout)
    {
        var connection = options.TargetVariable is { } variable ? Environment.GetEnvironmentVariable(variable) : null;
        if (options.TargetVariable is not null && string.IsNullOrWhiteSpace(connection))
        {
            stdout.WriteLine($"The environment variable {options.TargetVariable} holds no connection string.");
            return CliApp.Failed;
        }

        WorkbenchServer.Run(new WorkbenchSettings(Path.GetFullPath(onboardingPath), options.Port, connection, FullPath(options.Extract)) { Commit = GitRepository.Commit }, stdout);
        return CliApp.Ok;
    }

    private static string? FullPath(string? path) => path is null ? null : Path.GetFullPath(path);
}

using System.Globalization;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange workbench onboarding.yaml</c>: opens the mapping workbench on this machine. With
/// <c>--target-env</c> it also checks the mapping and every value against the new system's schema.
/// </summary>
internal static class WorkbenchCommand
{
    public sealed record Options(int Port, string? TargetVariable);

    public static Options? Parse(IReadOnlyList<string> args) => args switch
    {
        [] => new Options(5190, null),
        ["--port", var port] when int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) => new Options(number, null),
        ["--target-env", var variable] => new Options(5190, variable),
        ["--port", var port, "--target-env", var variable] when int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) => new Options(number, variable),
        _ => null,
    };

    public static int Run(string onboardingPath, Options options, TextWriter stdout)
    {
        var connection = options.TargetVariable is { } variable ? Environment.GetEnvironmentVariable(variable) : null;
        if (options.TargetVariable is not null && string.IsNullOrWhiteSpace(connection))
        {
            stdout.WriteLine($"The environment variable {options.TargetVariable} holds no connection string.");
            return CliApp.Failed;
        }

        WorkbenchServer.Run(Path.GetFullPath(onboardingPath), options.Port, connection, stdout);
        return CliApp.Ok;
    }
}

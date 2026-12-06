namespace Wayfinder.Exchange.Cli;

/// <summary>
/// The options of <c>run</c>. <c>--target-env</c> names the environment variable holding the new system's
/// connection string, so it never appears in a workspace or a shell history; <c>--load</c> commits, and needs
/// a target. <see cref="Connection"/> is the connection string once read from that variable.
/// </summary>
internal sealed record RunOptions(string? Output, string? TargetVariable, bool Load, string? Connection = null)
{
    private static readonly string[] Valued = ["--out", "--target-env"];

    public static RunOptions? Parse(IReadOnlyList<string> args)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--load")
            {
                values["--load"] = null;
            }
            else if (Valued.Contains(args[i]) && i + 1 < args.Count)
            {
                values[args[i]] = args[++i];
            }
            else
            {
                return null;
            }
        }

        var options = new RunOptions(values.GetValueOrDefault("--out"), values.GetValueOrDefault("--target-env"), values.ContainsKey("--load"));
        return options.Load && options.TargetVariable is null ? null : options;
    }
}

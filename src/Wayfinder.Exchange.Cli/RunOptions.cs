namespace Wayfinder.Exchange.Cli;

/// <summary>
/// The options of <c>run</c>. <c>--target-env</c> names the environment variable holding the new system's
/// connection string, so it never appears in a workspace or a shell history; <c>--load</c> commits, and needs
/// a target. <c>--extract</c> is the folder holding the extract's files, when they are kept outside the
/// workspace. <c>--expect</c> is an approved run record: the run must read exactly what it read.
/// </summary>
internal sealed record RunOptions(string? Output, string? TargetVariable, bool Load)
{
    public string? Extract { get; init; }

    public string? Expect { get; init; }

    public static RunOptions? Parse(IReadOnlyList<string> args)
    {
        if (CommandOptions.Parse(args, ["--out", "--target-env", "--extract", "--expect"], ["--load"]) is not { } values)
        {
            return null;
        }

        var options = new RunOptions(values.GetValueOrDefault("--out"), values.GetValueOrDefault("--target-env"), values.ContainsKey("--load"))
        {
            Extract = values.GetValueOrDefault("--extract"),
            Expect = values.GetValueOrDefault("--expect"),
        };
        return options.Load && options.TargetVariable is null ? null : options;
    }
}

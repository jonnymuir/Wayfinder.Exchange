namespace Wayfinder.Exchange.Cli;

/// <summary>
/// The options of <c>run</c>. <c>--target-env</c> names the environment variable holding the new system's
/// connection string, so it never appears in a workspace or a shell history; <c>--load</c> commits, and needs
/// a target. <c>--extract</c> is the folder holding the extract's files, when they are kept outside the
/// workspace.
/// </summary>
internal sealed record RunOptions(string? Output, string? TargetVariable, bool Load, string? Extract = null)
{
    public static RunOptions? Parse(IReadOnlyList<string> args)
    {
        if (CommandOptions.Parse(args, ["--out", "--target-env", "--extract"], ["--load"]) is not { } values)
        {
            return null;
        }

        var options = new RunOptions(values.GetValueOrDefault("--out"), values.GetValueOrDefault("--target-env"), values.ContainsKey("--load"), values.GetValueOrDefault("--extract"));
        return options.Load && options.TargetVariable is null ? null : options;
    }
}

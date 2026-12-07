using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange compare runs/6 runs/7 [--out comparison.json]</c>: what moved between two runs, each
/// a folder <c>run --out</c> wrote. Lists only differences: inputs, counts, checks, and target rows.
/// </summary>
internal static class CompareCommand
{
    public static int Run(string before, string after, string? output, TextWriter stdout)
    {
        string Read(string folder, string file) => File.ReadAllText(Path.Combine(folder, file));
        using var resultBefore = File.OpenRead(Path.Combine(before, "result.json"));
        using var resultAfter = File.OpenRead(Path.Combine(after, "result.json"));
        var comparison = RunComparison.Compare(Read(before, "run.json"), resultBefore, Read(after, "run.json"), resultAfter);
        if (output is not null)
        {
            File.WriteAllText(output, comparison.ToJson() + "\n");
        }

        stdout.WriteLine($"From {before} to {after}:");
        Write(comparison, stdout);
        return CliApp.Ok;
    }

    private static void Write(RunComparison comparison, TextWriter stdout)
    {
        static string Show(string? value) => value ?? "nothing";
        var lines = comparison.Inputs.Select(i => $"  {i.Name}: {Show(i.Before)} → {Show(i.After)}")
            .Concat(comparison.Counts.Select(c => $"  {c.Name}: {c.Before} → {c.After}"))
            .Concat(comparison.Checks.Select(c => $"  {c.Name}: {Show(c.Before)} → {Show(c.After)}"))
            .Concat(comparison.Rows.Select(r => $"  {r.Table} from {r.SourceRow} ({r.Key}): {r.Change}{string.Concat(r.Values.Select(v => $"; {v.Column} {Show(v.Before)} → {Show(v.After)}"))}"))
            .ToList();
        if (comparison.RowsNotListed > 0)
        {
            lines.Add($"  and {comparison.RowsNotListed} more rows (see --out)");
        }

        lines.DefaultIfEmpty("  nothing moved").ToList().ForEach(stdout.WriteLine);
    }
}

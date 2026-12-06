using System.Globalization;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Cli;

/// <summary>A run record, told in a few lines a person can read in a terminal.</summary>
internal static class RunReport
{
    private static string N(decimal n) => n.ToString(CultureInfo.InvariantCulture);

    public static void Write(RunRecord record, bool load, TextWriter stdout)
    {
        stdout.WriteLine($"{record.Onboarding.Key} v{N(record.Onboarding.Version)}, mapping {record.Mapping.Key} v{N(record.Mapping.Version)}: {(record.Passed ? "passed" : "not passed")}");
        foreach (var table in record.Targets)
        {
            stdout.WriteLine($"  {table.Table}: {N(table.WouldLoad)} of {N(table.Rows)} rows would load");
        }

        stdout.WriteLine($"  overrides applied: {N(record.OverridesApplied)}");
        foreach (var (code, count) in record.IssuesByCode)
        {
            stdout.WriteLine($"  issue {code}: {N(count)}");
        }

        foreach (var problem in record.Problems)
        {
            stdout.WriteLine($"  {problem.Code} at {problem.Path}: {problem.Message}");
        }

        WriteChecks(record.Checks, stdout);
        if (record.Target is { } target)
        {
            WriteTarget(target, load, stdout);
        }
    }

    private static void WriteChecks(CheckOutcomes checks, TextWriter stdout)
    {
        foreach (var control in checks.Controls)
        {
            stdout.WriteLine($"  control {control.Name}: {N(control.Actual)}{(control.Reconciled ? ", reconciled" : $", expected {N(control.Expected)}, off by {N(control.Difference)}")}");
        }

        foreach (var item in checks.Reconciliations)
        {
            var off = item.Groups.Where(g => g.Difference != 0).Select(g => $"{g.Group} off by {N(g.Difference)}");
            stdout.WriteLine($"  reconcile {item.Name}: {(item.Reconciled ? $"{N(item.Groups.Count)} groups reconciled" : string.Join(", ", off))}");
        }

        foreach (var example in checks.Examples)
        {
            var detail = example.Problem ?? string.Join("; ", example.Mismatches.Select(m => $"{m.Table}.{m.Column} expected {m.Expected}, got {m.Actual ?? "nothing"}"));
            stdout.WriteLine($"  example {example.Name}: {(example.Passed ? "holds" : detail)}");
        }
    }

    private static void WriteTarget(TargetOutcome target, bool load, TextWriter stdout)
    {
        foreach (var change in target.Changes)
        {
            stdout.WriteLine($"  database {change.RecordSet}: {N(change.Inserts)} to insert, {N(change.Updates)} to update, {N(change.Unchanged)} unchanged");
        }

        foreach (var problem in target.Problems)
        {
            stdout.WriteLine($"  database {problem.Code} ({problem.RecordSet} {problem.Key}): {problem.Message}");
        }

        foreach (var check in target.AfterLoad)
        {
            stdout.WriteLine($"  after load {check.Name}: {(check.Passed ? "holds" : check.Problem ?? $"returned {(check.Actual is { } a ? N(a) : "nothing")}, expected {N(check.Expected)}")}");
        }

        stdout.WriteLine(target.Loaded ? $"  loaded as batch {target.BatchId}"
            : load ? "  not loaded: the run did not pass, so nothing was written"
            : "  dry run: everything was staged and checked in the database, then rolled back");
    }
}

using System.Globalization;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange run onboarding.yaml [--out folder]</c>: runs an onboarding over its extract and
/// reports how it went. With <c>--out</c> it writes <c>result.json</c> (every source and target row) and
/// <c>run.json</c> (the run record). Exits 0 only when the run passed.
/// </summary>
internal static class RunCommand
{
    public static int Run(string onboardingPath, string? outputFolder, TextWriter stdout, TimeProvider clock)
    {
        OnboardingRun run;
        try
        {
            run = OnboardingRunner.Run(Workspace.Load(onboardingPath), clock);
        }
        catch (InvalidMappingBlueprintException ex)
        {
            ex.Diagnostics.ToList().ForEach(d => stdout.WriteLine($"{d.Code} at source profile {d.Path}: {d.Message}"));
            return CliApp.Failed;
        }
        catch (InvalidOnboardingException ex)
        {
            ex.Diagnostics.ToList().ForEach(d => stdout.WriteLine($"{d.Code} at {d.Path}: {d.Message}"));
            return CliApp.Failed;
        }

        if (outputFolder is not null)
        {
            Directory.CreateDirectory(outputFolder);
            File.WriteAllText(Path.Combine(outputFolder, "result.json"), run.Result.ToJson() + "\n");
            File.WriteAllText(Path.Combine(outputFolder, "run.json"), run.Record.ToJson() + "\n");
        }

        Report(run.Record, stdout);
        return run.Record.Passed ? CliApp.Ok : CliApp.Failed;
    }

    private static string N(decimal n) => n.ToString(CultureInfo.InvariantCulture);

    private static void Report(RunRecord record, TextWriter stdout)
    {
        stdout.WriteLine($"{record.Onboarding.Key} v{N(record.Onboarding.Version)}, mapping {record.Mapping.Key} v{N(record.Mapping.Version)}: {(record.Passed ? "passed" : "not passed")}");
        foreach (var target in record.Targets)
        {
            stdout.WriteLine($"  {target.Table}: {N(target.WouldLoad)} of {N(target.Rows)} rows would load");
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

        ReportChecks(record.Checks, stdout);
    }

    private static void ReportChecks(CheckOutcomes checks, TextWriter stdout)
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
}

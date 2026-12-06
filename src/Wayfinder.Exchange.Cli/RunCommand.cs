using System.Globalization;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange run onboarding.yaml [--out folder]</c>: runs an onboarding package over its
/// extract and reports how it went. With <c>--out</c> it writes <c>result.json</c> (every row) and
/// <c>run.json</c> (the run record) to the folder. Exits 0 only when the run passed: the batch
/// completed, every override applied and every control reconciled.
/// </summary>
internal static class RunCommand
{
    public static int Run(string packagePath, string? outputFolder, TextWriter stdout, TimeProvider clock)
    {
        var inputs = OnboardingFolder.Load(packagePath);
        OnboardingRun run;
        try
        {
            run = OnboardingRunner.Run(inputs.PackageYaml, inputs.BlueprintYaml, inputs.Files, clock);
        }
        catch (InvalidMappingBlueprintException ex)
        {
            ex.Diagnostics.ToList().ForEach(d => stdout.WriteLine($"{d.Code} at blueprint {d.Path}: {d.Message}"));
            return CliApp.Failed;
        }
        catch (InvalidOnboardingPackageException ex)
        {
            ex.Diagnostics.ToList().ForEach(d => stdout.WriteLine($"{d.Code} at {d.Path}: {d.Message}"));
            return CliApp.Failed;
        }

        if (outputFolder is not null)
        {
            Directory.CreateDirectory(outputFolder);
            File.WriteAllText(Path.Combine(outputFolder, "result.json"), SimulationResultJson.Serialize(run.Result) + "\n");
            File.WriteAllText(Path.Combine(outputFolder, "run.json"), run.Record.ToJson() + "\n");
        }

        Report(run.Record, stdout);
        return run.Record.Passed ? CliApp.Ok : CliApp.Failed;
    }

    private static void Report(RunRecord record, TextWriter stdout)
    {
        string N(decimal n) => n.ToString(CultureInfo.InvariantCulture);
        stdout.WriteLine($"{record.PackageKey} v{N(record.PackageVersion)} ({record.BlueprintKey} v{N(record.BlueprintVersion)}): {record.Status}, {(record.Passed ? "passed" : "not passed")}");
        foreach (var set in record.RecordSets)
        {
            stdout.WriteLine($"  {set.RecordSet}: {N(set.Rows)} rows, {N(set.WouldLoad)} would load");
        }

        stdout.WriteLine($"  overrides applied: {N(record.OverridesApplied)}");
        foreach (var (code, count) in record.IssuesByCode)
        {
            stdout.WriteLine($"  issue {code}: {N(count)}");
        }

        foreach (var problem in record.PackageIssues)
        {
            stdout.WriteLine($"  {problem.Code} at {problem.Path}: {problem.Message}");
        }

        foreach (var control in record.Controls)
        {
            var outcome = control.Reconciled ? "reconciled" : $"expected {N(control.Expected)}, off by {N(control.Difference)}";
            stdout.WriteLine($"  control {control.Name}: {N(control.Actual)}, {outcome}{(control.Problem is null ? "" : $" ({control.Problem})")}");
        }
    }
}

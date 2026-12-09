using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.SqlServer;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange run onboarding.yaml</c>: runs an onboarding over its extract. With a target, it
/// first checks the mapping against the new system's schema and every value against its column, then
/// stages the load in the database, runs the after-load checks and rolls back; with <c>--load</c> it commits
/// instead, if everything passed and the files are exactly as committed. <c>--extract</c> reads the extract from
/// another folder. <c>--expect</c> refuses a run whose inputs are not those of an approved run record. <c>--out</c> writes <c>result.json</c> and <c>run.json</c>. Exits 0 only
/// when the run passed.
/// </summary>
internal static class RunCommand
{
    public static int Run(string onboardingPath, RunOptions options, TextWriter stdout, TimeProvider clock)
    {
        var connection = options.TargetVariable is { } variable ? Environment.GetEnvironmentVariable(variable) : null;
        if (options.TargetVariable is not null && string.IsNullOrWhiteSpace(connection))
        {
            stdout.WriteLine($"The environment variable {options.TargetVariable} holds no connection string.");
            return CliApp.Failed;
        }

        try
        {
            return Run(onboardingPath, options, connection, new Output(stdout, clock));
        }
        catch (InvalidSourceProfileException ex)
        {
            ex.Diagnostics.ToList().ForEach(d => stdout.WriteLine($"{d.Code} at source profile {d.Path}: {d.Message}"));
        }
        catch (InvalidOnboardingException ex)
        {
            ex.Diagnostics.ToList().ForEach(d => stdout.WriteLine($"{d.Code} at {d.Path}: {d.Message}"));
        }
        catch (SqlException ex)
        {
            stdout.WriteLine($"The new system's database: {ex.Message}");
        }

        return CliApp.Failed;
    }

    /// <summary>Where a run reports, and the clock it records.</summary>
    private sealed record Output(TextWriter Out, TimeProvider Clock);

    private static int Run(string onboardingPath, RunOptions options, string? connection, Output output)
    {
        var (stdout, clock) = (output.Out, output.Clock);
        var inputs = Workspace.Load(onboardingPath, options.Extract is { } extract ? Path.GetFullPath(extract) : null);
        inputs = inputs with { Commit = GitRepository.Commit(inputs.Paths) };
        if (options.Load && inputs.Commit is not { Clean: true })
        {
            stdout.WriteLine("LOAD_NOT_COMMITTED: a load reads only committed files, exactly as committed, so what loads is what was reviewed. Commit workspace.yaml, the onboarding, the mapping and the source profile first.");
            return CliApp.Failed;
        }

        var schema = connection is null ? null : OnboardingLoad.ReadSchema(connection, WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping"));
        using var run = OnboardingRunner.RunOnDisk(inputs, clock, schema: schema);
        if (NotAsApproved(options, run.Record) is { Count: > 0 } differences)
        {
            differences.ToList().ForEach(d => stdout.WriteLine($"RUN_NOT_AS_EXPECTED {d.Name}: approved {d.Before ?? "none"}, this run {d.After ?? "none"}"));
            return CliApp.Failed;
        }

        var record = connection is null ? run.Record : run.Record.WithTarget(OnboardingLoad.Apply(run, connection, options.Load, clock.GetUtcNow()));
        if (options.Output is { } folder)
        {
            Directory.CreateDirectory(folder);
            using (var result = File.Create(Path.Combine(folder, "result.json")))
            {
                run.WriteResult(result);
                result.WriteByte((byte)'\n');
            }

            File.WriteAllText(Path.Combine(folder, "run.json"), record.ToJson() + "\n");
        }

        RunReport.Write(record, options.Load, stdout);
        return record.Passed ? CliApp.Ok : CliApp.Failed;
    }

    /// <summary>How the run's inputs differ from the approved run record's, if it was given one.</summary>
    private static IReadOnlyList<InputChange> NotAsApproved(RunOptions options, RunRecord record) =>
        options.Expect is { } approved ? RunComparison.InputsDiffer(File.ReadAllText(approved), record.ToJson()) : [];
}

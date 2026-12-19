using AwesomeAssertions;
using System.Text.Json;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Cli;

public sealed class CliAppTests
{
    [Theory]
    [InlineData("transform", "x")]
    [InlineData("simulate", "file.csv", "blueprint.yaml")]
    [InlineData("run", "onboarding.yaml", "--out", "a", "--out", "b")]
    [InlineData("workbench", "onboarding.yaml", "--port", "web")]
    public void Unknown_arguments_print_usage(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        CliApp.Run(args, stdout, stderr).Should().Be(CliApp.Usage);

        stderr.ToString().Should().Contain("Usage:").And.Contain("run <onboarding.yaml>").And.NotContain("simulate");
    }

    [Fact]
    public void An_onboarding_that_cannot_be_read_is_reported_with_its_reason()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        CliApp.Run(["run", Path.Combine(Path.GetTempPath(), "no-such-onboarding", "onboarding.yaml")], stdout, stderr).Should().Be(CliApp.Failed);

        stderr.ToString().Should().NotBeEmpty();
    }

    [Fact]
    public void A_run_reads_an_extract_kept_outside_the_workspace_and_names_it_by_the_same_hashes()
    {
        var workspace = ExampleWorkspace.Copy("exchange-cli");
        var extract = ExampleWorkspace.MoveExtractOut(workspace);
        var onboarding = Path.Combine(workspace, ExampleWorkspace.Onboarding);
        var output = Path.Combine(workspace, "run");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        CliApp.Run(["run", onboarding], stdout, stderr).Should().Be(CliApp.Failed);
        CliApp.Run(["run", onboarding, "--extract", extract, "--out", output], stdout, stderr).Should().Be(CliApp.Ok);

        var expected = Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "expected-run.json");
        ExtractHash(Path.Combine(output, "run.json")).Should().Be(ExtractHash(expected));
    }

    private static string ExtractHash(string runRecord)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(runRecord));
        return json.RootElement.GetProperty("extractHash").GetString()!;
    }

    [Fact]
    public void Check_leaves_out_what_the_workspace_repository_ignores()
    {
        var workspace = ExampleWorkspace.Copy("exchange-check-git");
        var marker = Path.Combine(workspace, "workspace.yaml");
        File.WriteAllText(marker, File.ReadAllText(marker).Replace("data: synthetic\n", "", StringComparison.Ordinal));
        Git.Run(workspace, "init", "--quiet");
        using var stdout = new StringWriter();

        CliApp.Run(["check", workspace], stdout, TextWriter.Null).Should().Be(CliApp.Failed);
        File.WriteAllText(Path.Combine(workspace, ".gitignore"), "extract/\n");
        CliApp.Run(["check", workspace], stdout, TextWriter.Null).Should().Be(CliApp.Ok, stdout.ToString());
    }


    [Fact]
    public void A_run_names_the_commit_its_files_came_from_and_whether_they_are_exactly_as_committed()
    {
        var workspace = ExampleWorkspace.Copy("exchange-commit");
        var onboarding = Path.Combine(workspace, ExampleWorkspace.Onboarding);
        File.WriteAllText(Path.Combine(workspace, ".gitignore"), "runs/\n");
        Git.Run(workspace, "init", "--quiet");
        Git.Commit(workspace, "Start", ".gitignore");

        Commit(RunRecord(onboarding, Path.Combine(workspace, "runs", "1"))).Should().BeNull("the onboarding's files are not committed yet");
        Git.Commit(workspace, "The juggling club");
        var head = Git.Run(workspace, "rev-parse", "HEAD");
        Commit(RunRecord(onboarding, Path.Combine(workspace, "runs", "2"))).Should().Be((head, true));
        File.AppendAllText(Path.Combine(workspace, "incumbents", "oldclub", "mapping.yaml"), "# changed\n");
        Commit(RunRecord(onboarding, Path.Combine(workspace, "runs", "3"))).Should().Be((head, false));
    }

    private static string RunRecord(string onboarding, string output)
    {
        CliApp.Run(["run", onboarding, "--out", output], TextWriter.Null, TextWriter.Null);
        return File.ReadAllText(Path.Combine(output, "run.json"));
    }

    private static (string Id, bool Clean)? Commit(string runRecord)
    {
        using var json = JsonDocument.Parse(runRecord);
        return json.RootElement.TryGetProperty("commit", out var commit)
            ? (commit.GetProperty("id").GetString()!, commit.GetProperty("clean").GetBoolean())
            : null;
    }

    [Fact]
    public void A_load_reads_only_files_exactly_as_committed()
    {
        var workspace = Git.CommittedExample("exchange-load-committed");
        File.AppendAllText(Path.Combine(workspace, "incumbents", "oldclub", "mapping.yaml"), "# not reviewed\n");
        var variable = $"EXCHANGE_TEST_UNUSED_{Environment.ProcessId}";
        Environment.SetEnvironmentVariable(variable, "Server=nowhere");
        using var stdout = new StringWriter();

        CliApp.Run(["run", Path.Combine(workspace, ExampleWorkspace.Onboarding), "--target-env", variable, "--load"], stdout, TextWriter.Null).Should().Be(CliApp.Failed);

        stdout.ToString().Should().StartWith("LOAD_NOT_COMMITTED");
    }

    [Fact]
    public void A_run_expected_to_read_what_was_approved_is_refused_when_it_does_not()
    {
        var workspace = Git.CommittedExample("exchange-expect");
        var onboarding = Path.Combine(workspace, ExampleWorkspace.Onboarding);
        CliApp.Run(["run", onboarding, "--out", Path.Combine(workspace, "runs", "approved")], TextWriter.Null, TextWriter.Null).Should().Be(CliApp.Ok);
        var approved = Path.Combine(workspace, "runs", "approved", "run.json");
        using var stdout = new StringWriter();

        CliApp.Run(["run", onboarding, "--expect", approved], stdout, TextWriter.Null).Should().Be(CliApp.Ok, stdout.ToString());
        File.AppendAllText(Path.Combine(workspace, "onboardings", "juggling-club", "extract", "payments.csv"), "R1099,JC0001,2026-02-05,45.00,S\n");
        CliApp.Run(["run", onboarding, "--expect", approved], stdout, TextWriter.Null).Should().Be(CliApp.Failed);

        stdout.ToString().Should().Contain("RUN_NOT_AS_EXPECTED extract payments: approved ");
    }
}

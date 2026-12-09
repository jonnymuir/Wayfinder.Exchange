using FluentAssertions;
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
        Git(workspace, "init", "--quiet");
        using var stdout = new StringWriter();

        CliApp.Run(["check", workspace], stdout, TextWriter.Null).Should().Be(CliApp.Failed);
        File.WriteAllText(Path.Combine(workspace, ".gitignore"), "extract/\n");
        CliApp.Run(["check", workspace], stdout, TextWriter.Null).Should().Be(CliApp.Ok, stdout.ToString());
    }

    private static void Git(string folder, params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = folder };
        args.ToList().ForEach(start.ArgumentList.Add);
        using var git = System.Diagnostics.Process.Start(start)!;
        git.WaitForExit();
        git.ExitCode.Should().Be(0);
    }
}

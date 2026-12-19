using AwesomeAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Cli;

/// <summary><c>init</c> starts a workspace repository that runs on this version, and never writes over a file.</summary>
public sealed class InitCommandTests
{
    private readonly string _folder = Path.Combine(Directory.CreateTempSubdirectory("exchange-init").FullName, "clubs");

    [Fact]
    public void A_new_workspace_pins_this_version_keeps_extracts_out_and_checks_every_pull_request()
    {
        CliApp.Run(["init", _folder, "--title", "Clubs: it's the new system"], TextWriter.Null, TextWriter.Null).Should().Be(CliApp.Ok);

        Workspace.Check(_folder);
        var workspace = WorkspaceYaml.Deserialize<WorkspaceDefinition>(File.ReadAllText(Path.Combine(_folder, "workspace.yaml")), "workspace");
        (workspace.Title, workspace.Exchange).Should().Be(("Clubs: it's the new system", ExchangeVersion.Current));
        File.ReadAllText(Path.Combine(_folder, ".gitignore")).Should().Contain("extract/\n").And.Contain("runs/\n");
        File.ReadAllText(Path.Combine(_folder, ".github", "workflows", "check.yml")).Should().Contain($"wayfinder-exchange:{ExchangeVersion.Current} check /workspace");
        File.ReadAllText(Path.Combine(_folder, "README.md")).Should().StartWith("# Clubs: it's the new system\n").And.Contain("classified like the extract");
        File.Exists(Path.Combine(_folder, ".github", "CODEOWNERS")).Should().BeTrue();
        File.ReadAllText(Path.Combine(_folder, ".github", "workflows", "load.yml")).Should().Contain("--load")
            .And.Contain("--expect \"$ONBOARDING/approved-run.json\"").And.Contain($"gh release download v{ExchangeVersion.Current}").And.Contain("environment: production");
        CliApp.Run(["check", _folder], TextWriter.Null, TextWriter.Null).Should().Be(CliApp.Ok);
    }

    [Fact]
    public void A_folder_holding_any_of_the_files_is_refused_and_nothing_is_written()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "README.md"), "Ours.\n");
        using var stdout = new StringWriter();

        CliApp.Run(["init", _folder], stdout, TextWriter.Null).Should().Be(CliApp.Failed);

        stdout.ToString().Should().Contain("README.md");
        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Should().ContainSingle();
        File.ReadAllText(Path.Combine(_folder, "README.md")).Should().Be("Ours.\n");
    }
}

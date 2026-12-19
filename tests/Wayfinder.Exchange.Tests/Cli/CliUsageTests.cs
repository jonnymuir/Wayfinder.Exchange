using AwesomeAssertions;
using Wayfinder.Exchange.Cli;

namespace Wayfinder.Exchange.Tests.Cli;

/// <summary>Asking for help prints how each command is used, and an option where a file or folder goes is a usage mistake, never a name.</summary>
public sealed class CliUsageTests
{
    [Theory]
    [InlineData("--help")]
    [InlineData("init", "--help")]
    [InlineData("run", "-h")]
    [InlineData("help")]
    public void Help_prints_how_each_command_is_used_and_does_nothing_else(params string[] args)
    {
        using var stdout = new StringWriter();

        CliApp.Run(args, stdout, TextWriter.Null).Should().Be(CliApp.Ok);

        stdout.ToString().Should().Contain("wayfinder-exchange init <folder>").And.Contain("wayfinder-exchange mcp <workspace folder>");
        Directory.Exists(Path.GetFullPath("--help")).Should().BeFalse("init must not take --help for the folder to create");
    }

    [Theory]
    [InlineData("init", "--title")]
    [InlineData("check", "--extract")]
    [InlineData("run", "--load")]
    public void An_option_where_a_file_or_folder_goes_is_a_usage_mistake(params string[] args)
    {
        using var stderr = new StringWriter();

        CliApp.Run(args, TextWriter.Null, stderr).Should().Be(CliApp.Usage);

        stderr.ToString().Should().Contain("Usage:");
        Directory.Exists(Path.GetFullPath(args[1])).Should().BeFalse();
    }
}

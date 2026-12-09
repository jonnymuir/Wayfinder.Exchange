using FluentAssertions;
using Wayfinder.Exchange.Cli;

namespace Wayfinder.Exchange.Tests.Cli;

public sealed class CliAppTests
{
    [Theory]
    [InlineData("transform", "x")]
    [InlineData("simulate", "file.csv", "blueprint.yaml")]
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
}

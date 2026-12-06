using FluentAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>Comparing two runs shows exactly what moved, and only that: inputs, counts, checks and rows.</summary>
public class CompareTests
{
    private static readonly OnboardingInputs Inputs = Workspace.Load(Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml"));

    private static (string Run, string Result) Json(OnboardingInputs inputs)
    {
        var run = OnboardingRunner.Run(inputs, TimeProvider.System);
        return (run.Record.ToJson(), run.Result.ToJson());
    }

    private static RunComparison Compare(OnboardingInputs before, OnboardingInputs after)
    {
        var (b, a) = (Json(before), Json(after));
        return RunComparison.Compare(b.Run, b.Result, a.Run, a.Result);
    }

    private static OnboardingInputs WithoutOverrides() => Inputs with
    {
        OnboardingYaml = Inputs.OnboardingYaml[..Inputs.OnboardingYaml.IndexOf("overrides:", StringComparison.Ordinal)]
            + Inputs.OnboardingYaml[Inputs.OnboardingYaml.IndexOf("controls:", StringComparison.Ordinal)..],
    };

    [Fact]
    public void Adding_the_overrides_shows_the_counts_checks_and_rows_they_fixed()
    {
        var comparison = Compare(WithoutOverrides(), Inputs);

        comparison.Inputs.Should().ContainSingle(i => i.Name == "onboarding");
        comparison.Counts.Should().Contain(new CountChange("people would load", 7, 10)).And.Contain(new CountChange("issue BORN_BEFORE_1900", 1, 0));
        comparison.Checks.Should().Contain(new CheckChange("control Members in OldClub", "7, off by -3", "10, reconciled"));
        comparison.Rows.Should().ContainEquivalentOf(new RowChange("people", "JC0004", "members!R5", "Error to Clean", [new ValueChange("date_of_birth", "1887-02-14", "1987-02-14")]));
        comparison.Rows.Should().ContainEquivalentOf(new RowChange("payments", "R1012", "payments!R13", "added (Clean)", []));
    }

    [Fact]
    public void A_changed_transform_lists_each_value_it_changed()
    {
        var mapping = Inputs.MappingYaml.Replace("first_name:    trim(firstName)", "first_name:    upper(trim(firstName))", StringComparison.Ordinal);

        var comparison = Compare(Inputs, Inputs with { MappingYaml = mapping });

        comparison.Inputs.Should().ContainSingle().Which.Name.Should().Be("mapping");
        comparison.Rows.Should().HaveCount(10).And.OnlyContain(r => r.Table == "people" && r.Change == "changed" && r.Values.Single().Column == "first_name");
        comparison.Rows.Single(r => r.Key == "JC0001").Values.Single().Should().Be(new ValueChange("first_name", "Ada", "ADA"));
    }

    [Fact]
    public void Two_runs_of_the_same_inputs_compare_as_nothing_moved()
    {
        var output = Directory.CreateTempSubdirectory("exchange-compare").FullName;
        var onboarding = Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml");
        CliApp.Run(["run", onboarding, "--out", Path.Combine(output, "1")], TextWriter.Null, TextWriter.Null);
        CliApp.Run(["run", onboarding, "--out", Path.Combine(output, "2")], TextWriter.Null, TextWriter.Null);
        using var stdout = new StringWriter();

        CliApp.Run(["compare", Path.Combine(output, "1"), Path.Combine(output, "2")], stdout, TextWriter.Null).Should().Be(CliApp.Ok);

        stdout.ToString().Should().EndWith("  nothing moved\n");
    }
}

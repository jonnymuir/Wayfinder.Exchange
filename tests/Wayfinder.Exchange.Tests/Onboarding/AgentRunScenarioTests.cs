using System.Text.Json;
using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>
/// The agent run's juggling licences scenario stays one an agent can do with the tools as they are: its reference solution
/// passes, and loads exactly what the grading expects.
/// </summary>
public sealed class AgentRunScenarioTests
{
    private static readonly string Scenario = Path.Combine("agent-run", "juggling-licences");

    [Fact]
    public void The_reference_solution_passes_and_loads_what_the_grading_expects()
    {
        var onboarding = Path.Combine(Scenario, "grading", "solution", "onboardings", "juggling-licences", "onboarding.yaml");
        var run = OnboardingRunner.Run(Workspace.Load(onboarding, Path.GetFullPath(Path.Combine(Scenario, "extract"))), TimeProvider.System);
        using var expect = JsonDocument.Parse(File.ReadAllText(Path.Combine(Scenario, "grading", "expect.json")));

        run.Record.Passed.Should().BeTrue();
        run.Record.OverridesApplied.Should().Be(2);
        foreach (var table in expect.RootElement.GetProperty("wouldLoad").EnumerateObject())
        {
            run.Record.Targets.Single(t => t.Table == table.Name).WouldLoad.Should().Be(table.Value.GetInt32(), table.Name);
        }

        run.Record.IssuesByCode.Should().Equal(new Dictionary<string, int> { ["ORPHAN_ROW"] = 1 });
    }
}

using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// The juggling club without its overrides: its problems grouped by code, each row saying the member it holds and
/// how to fix it, and an override decided in the workbench written into the onboarding as one more item.
/// </summary>
public sealed class WorkbenchTriageTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-triage");

    private string OnboardingFile => Path.Combine(_workspace, ExampleWorkspace.Onboarding);

    public WorkbenchTriageTests()
    {
        var yaml = File.ReadAllText(OnboardingFile);
        File.WriteAllText(OnboardingFile, yaml[..yaml.IndexOf("overrides:", StringComparison.Ordinal)] + yaml[yaml.IndexOf("controls:", StringComparison.Ordinal)..]);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);
    }

    private WorkbenchSession Session() => new(new WorkbenchSettings(OnboardingFile, 0), new FixedClock());

    private static OverrideRequest Grade(string key = "JC0007", string reason = "The coaching lead assessed Gita as Intermediate.") =>
        new("members", key, "grade", "I", reason, "data.officer");

    [Fact]
    public void Problems_are_grouped_by_code_with_the_member_each_holds_and_how_to_fix_it()
    {
        var groups = Session().View().Exceptions;

        groups.Select(g => g.Severity == "error" ? 0 : g.Severity == "held" ? 1 : 2).Should().BeInAscendingOrder();
        var grade = groups.Single(g => g.Code == "UNMAPPED_CODE").Shown.Single(r => r.Member == "JC0007");
        grade.Where.Should().Be("members (extract)");
        grade.Override.Should().Be(new OverrideTarget("members", "JC0007", "grade", "X", grade.Override!.Cell));
        grade.Rule!.Should().Match<RuleLink>(r => r.Role == "source" && r.Path == "files.members.columns.grade" && r.Line > 0);
        var born = groups.Single(g => g.Code == "BORN_BEFORE_1900").Shown.Single();
        born.Override.Should().Be(new OverrideTarget("members", "JC0004", "dateOfBirth", null, "members!R5"), "the rule reads only date_of_birth, which reads only the member's dateOfBirth");
        born.Rule!.Path.Should().Be("rules[0]");
        var held = groups.Single(g => g.Code == "AGGREGATE_HELD");
        held.Severity.Should().Be("held");
        held.Shown.Should().Contain(r => r.Member == "JC0002", "JC0002's payment R1012 has an error, so the whole member is held");
    }

    [Fact]
    public void An_override_decided_here_is_added_as_one_more_item_and_the_rest_of_the_file_is_left_alone()
    {
        var before = File.ReadAllText(OnboardingFile);

        var (view, problems) = Session().AddOverride(Grade());

        problems.Should().BeEmpty();
        File.ReadAllText(OnboardingFile).Should().Be(before.TrimEnd('\n') + """

            overrides:
              - file: members
                key: JC0007
                column: grade
                value: I
                reason: The coaching lead assessed Gita as Intermediate.
                by: data.officer
                on: 2026-12-09

            """.ReplaceLineEndings("\n"));
        view!.Exceptions.SelectMany(g => g.Shown).Should().NotContain(r => r.Member == "JC0007");
    }

    [Theory]
    [InlineData("JC9999", "A reason.", "OVERRIDE_KEY_NOT_FOUND")]
    [InlineData("JC0007", " ", "OVERRIDE_REASON_MISSING")]
    public void An_override_that_would_not_apply_is_refused_and_nothing_is_written(string key, string reason, string code)
    {
        var before = File.ReadAllText(OnboardingFile);

        var (view, problems) = Session().AddOverride(Grade(key, reason));

        view.Should().BeNull();
        problems.Select(p => p.Code).Should().Contain(code);
        File.ReadAllText(OnboardingFile).Should().Be(before);
    }

    [Fact]
    public void A_cell_already_overridden_is_changed_in_the_yaml_view_not_overridden_twice()
    {
        var session = Session();
        session.AddOverride(Grade());

        session.AddOverride(Grade()).Problems.Should().ContainSingle().Which.Code.Should().Be("OVERRIDE_EXISTS");
    }
}

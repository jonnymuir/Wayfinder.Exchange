using AwesomeAssertions;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// Each worked example shows every value it expects beside what the run gave, so a person sees what holds as well as
/// what does not.
/// </summary>
public sealed class WorkbenchExamplesTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-examples");

    private string OnboardingFile => Path.Combine(_workspace, ExampleWorkspace.Onboarding);

    private WorkbenchSession Session() => new(new WorkbenchSettings(OnboardingFile, 0), TimeProvider.System);

    private static ExampleView Dev(WorkbenchView view) => view.Examples.Single(e => e.Name == "Dev's corrected date of birth");

    [Fact]
    public void An_example_that_holds_shows_every_value_it_expects_with_what_the_run_gave()
    {
        var dev = Dev(Session().View());

        (dev.Passed, dev.File, dev.Key).Should().Be((true, "members", "JC0004"));
        dev.Values.Should().HaveCount(7).And.OnlyContain(v => v.Matches);
        dev.Values.Should().Contain(new ExampleValue("people", "date_of_birth", "1987-02-14", "1987-02-14", true));
    }

    [Fact]
    public void A_value_the_run_gives_differently_is_marked_and_the_rest_still_hold()
    {
        var session = Session();

        var dev = Dev(session.SetColumn(new TargetColumn("people", "last_name"), "upper(trim(surname))").View!);

        dev.Passed.Should().BeFalse();
        dev.Values.Single(v => v.Column == "last_name").Should().Be(new ExampleValue("people", "last_name", "Raman", "RAMAN", false));
        dev.Values.Where(v => v.Column != "last_name").Should().OnlyContain(v => v.Matches);
    }

    [Fact]
    public void An_example_of_a_member_the_extract_does_not_have_says_so_and_gives_nothing()
    {
        File.WriteAllText(OnboardingFile, File.ReadAllText(OnboardingFile).Replace("source: { members: JC0004 }", "source: { members: JC9999 }", StringComparison.Ordinal));

        var dev = Dev(Session().View());

        dev.Problem.Should().Contain("JC9999");
        dev.Values.Should().OnlyContain(v => v.Actual == null && !v.Matches);
    }
}

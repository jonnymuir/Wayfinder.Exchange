using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// After each change the workbench says what it did: against the run before the files changed, every input, count,
/// check and row that moved; against the approved run, every input, count and check.
/// </summary>
public sealed class WorkbenchChangesTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-changes");

    private WorkbenchSession Session() => new(new WorkbenchSettings(Path.Combine(_workspace, ExampleWorkspace.Onboarding), 0), TimeProvider.System);

    private static readonly TargetColumn FirstName = new("people", "first_name");

    [Fact]
    public void The_first_run_has_nothing_to_compare_with()
    {
        Session().View().Changes!.SincePrevious.Should().BeNull();
    }

    [Fact]
    public void A_change_shows_the_input_rows_and_checks_it_moved()
    {
        var session = Session();
        session.View();

        var changes = session.SetColumn(FirstName, "upper(trim(firstName))").View!.Changes!.SincePrevious!;

        changes.Inputs.Select(i => i.Name).Should().Equal("mapping");
        changes.Rows.Should().Contain(r => r.Table == "people" && r.Values.Any(v => v.Column == "first_name" && v.Before == "Ada" && v.After == "ADA"));
        changes.Rows.Should().OnlyContain(r => r.Table == "people");
        changes.Checks.Should().Contain(c => c.Name.StartsWith("example ", StringComparison.Ordinal) && c.After == "does not hold");
    }

    [Fact]
    public void Running_the_same_files_again_keeps_what_the_last_change_did()
    {
        var session = Session();
        session.View();
        session.SetColumn(FirstName, "upper(trim(firstName))");

        session.View().Changes!.SincePrevious!.Inputs.Select(i => i.Name).Should().Equal("mapping");
    }

    [Fact]
    public void A_preview_or_a_refused_change_is_not_a_run_to_compare_with()
    {
        var session = Session();
        session.View();

        session.Preview(FirstName, "upper(trim(firstName))");
        session.SetColumn(FirstName, "trim(forename)").View.Should().BeNull();

        session.View().Changes!.SincePrevious.Should().BeNull();
    }

    [Fact]
    public void Against_the_approved_run_it_shows_the_inputs_and_checks_that_moved()
    {
        var session = Session();
        session.View().Changes!.SinceApproved.Should().BeNull("nothing is approved yet");
        session.Approve().View!.Changes!.SinceApproved.Should().Match<RunComparison>(c => c.Inputs.Count == 0 && c.Counts.Count == 0 && c.Checks.Count == 0);

        var since = session.SetColumn(FirstName, "upper(trim(firstName))").View!.Changes!.SinceApproved!;

        since.Inputs.Select(i => i.Name).Should().Equal("mapping");
        since.Checks.Should().Contain(c => c.After == "does not hold");
        since.Rows.Should().BeEmpty();
    }
}

using AwesomeAssertions;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>The workbench runs a large extract as a sample of its members, so every view and preview takes a moment.</summary>
public class WorkbenchSampleTests
{
    [Fact]
    public void A_large_extract_shows_as_a_sample_without_the_checks_that_count_the_whole_extract()
    {
        var session = new WorkbenchSession(new WorkbenchSettings(Path.Combine(LargeWorkspace.Write(), LargeWorkspace.Onboarding), 0), TimeProvider.System);

        var view = session.View();

        // The first 1,000 members, the one the worked example names, and the one whose payment is overridden.
        view.Sample.Should().Be(new SampleView(1002, LargeWorkspace.Members));
        view.Tables.Single(t => t.Table == "people").Rows.Should().Be(1002);
        view.Tables.Single(t => t.Table == "payments").Rows.Should().Be(1002 * LargeWorkspace.PaymentsEach);
        view.Checks!.Controls.Should().BeEmpty();
        view.Checks.Examples.Should().ContainSingle().Which.Passed.Should().BeTrue();
        view.Onboarding.Passed.Should().BeTrue();
    }

    [Fact]
    public void A_small_extract_shows_whole()
    {
        var session = new WorkbenchSession(new WorkbenchSettings(Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml"), 0), TimeProvider.System);

        session.View().Sample.Should().BeNull();
    }

    [Fact]
    public void An_extract_kept_outside_the_workspace_is_read_from_the_folder_given()
    {
        var workspace = ExampleWorkspace.Copy("exchange-workbench-extract");
        var extract = ExampleWorkspace.MoveExtractOut(workspace);

        var view = new WorkbenchSession(new WorkbenchSettings(Path.Combine(workspace, ExampleWorkspace.Onboarding), 0, ExtractFolder: extract), TimeProvider.System).View();

        view.Onboarding.Passed.Should().BeTrue();
    }
}

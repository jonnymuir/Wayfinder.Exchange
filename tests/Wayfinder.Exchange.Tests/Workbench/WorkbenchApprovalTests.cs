using AwesomeAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// The workbench shows the run as a reviewer approves it, saves it as the approved run a load loads exactly, and
/// says when the files have moved on from it.
/// </summary>
public sealed class WorkbenchApprovalTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-approval");

    private string Onboarding => Path.Combine(_workspace, ExampleWorkspace.Onboarding);

    private string ApprovedRun => Path.Combine(_workspace, "onboardings", "juggling-club", "approved-run.json");

    private WorkbenchSession Session(Func<IReadOnlyList<string>, WorkspaceCommit?>? commit = null) =>
        new(new WorkbenchSettings(Onboarding, 0) { Commit = commit }, TimeProvider.System);

    [Fact]
    public void A_run_shows_every_input_by_hash_and_the_commit_its_files_came_from()
    {
        var approval = Session(_ => new WorkspaceCommit("abc123", Clean: true)).View().Approval!;

        approval.Exchange.Should().Be(ExchangeVersion.Current);
        approval.Commit.Should().Be(new WorkspaceCommit("abc123", true));
        approval.Inputs.Select(i => i.Name).Should().Equal("onboarding", "mapping", "source profile", "extract addresses", "extract members", "extract payments");
        approval.Inputs.Should().OnlyContain(i => i.Hash.Length == 64);
        (approval.Approved, approval.CannotApprove).Should().Be((false, null));
    }

    [Fact]
    public void Approving_saves_the_run_record_a_load_expects_and_a_later_change_shows_against_it()
    {
        var session = Session();

        var (view, problems) = session.Approve();

        problems.Should().BeEmpty();
        view!.Approval!.Should().Match<ApprovalView>(a => a.Approved && a.Differences.Count == 0);
        CliApp.Run(["run", Onboarding, "--expect", ApprovedRun], TextWriter.Null, TextWriter.Null).Should().Be(CliApp.Ok);
        session.SetColumn(new TargetColumn("people", "first_name"), "upper(trim(firstName))");
        session.View().Approval!.Differences.Select(d => d.Name).Should().Equal("mapping");
    }

    [Fact]
    public void A_run_that_does_not_pass_cannot_be_approved_and_nothing_is_saved()
    {
        Session().SetColumn(new TargetColumn("people", "first_name"), "upper(trim(firstName))");

        var (view, problems) = Session().Approve();

        view.Should().BeNull();
        problems.Should().ContainSingle().Which.Code.Should().Be("APPROVAL_REFUSED");
        File.Exists(ApprovedRun).Should().BeFalse();
    }

    [Fact]
    public void A_sample_of_a_large_extract_cannot_be_approved()
    {
        var onboarding = Path.Combine(LargeWorkspace.Write(), LargeWorkspace.Onboarding);
        var session = new WorkbenchSession(new WorkbenchSettings(onboarding, 0), TimeProvider.System);

        session.View().Approval!.CannotApprove.Should().Contain("sample");
        session.Approve().Problems.Should().ContainSingle().Which.Code.Should().Be("APPROVAL_REFUSED");
        File.Exists(Path.Combine(Path.GetDirectoryName(onboarding)!, "approved-run.json")).Should().BeFalse();
    }
}

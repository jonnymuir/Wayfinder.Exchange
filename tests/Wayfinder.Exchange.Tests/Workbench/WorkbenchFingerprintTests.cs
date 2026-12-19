using AwesomeAssertions;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// The workbench's fingerprint moves whenever something a view shows changes on disk, and only then, so the page
/// shows a change made by an editor, an agent or git without Run again.
/// </summary>
public sealed class WorkbenchFingerprintTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-fingerprint");

    private string Onboarding => Path.Combine(_workspace, ExampleWorkspace.Onboarding);

    private string InOnboarding(string name) => Path.Combine(Path.GetDirectoryName(Onboarding)!, name);

    private WorkbenchSession Session() => new(new WorkbenchSettings(Onboarding, 0), TimeProvider.System);

    [Fact]
    public void It_stays_the_same_while_nothing_changes()
    {
        var session = Session();

        session.Fingerprint().Should().Be(session.Fingerprint()).And.Be(Session().Fingerprint());
    }

    [Fact]
    public void A_change_to_any_file_the_onboarding_reads_moves_it()
    {
        var session = Session();
        var mapping = Path.Combine(_workspace, "incumbents", "oldclub", "mapping.yaml");
        var before = session.Fingerprint();

        File.AppendAllText(mapping, "# reviewed\n");

        session.Fingerprint().Should().NotBe(before);
    }

    [Fact]
    public void A_change_to_the_extract_moves_it_without_reading_the_extract()
    {
        var session = Session();
        var before = session.Fingerprint();

        File.AppendAllText(InOnboarding(Path.Combine("extract", "payments.csv")), "R9999,JC0001,2026-03-01,1.00\n");

        session.Fingerprint().Should().NotBe(before);
    }

    [Fact]
    public void Approving_a_run_moves_it()
    {
        var session = Session();
        var before = session.Fingerprint();

        session.Approve();

        File.Exists(InOnboarding("approved-run.json")).Should().BeTrue();
        session.Fingerprint().Should().NotBe(before);
    }

    [Fact]
    public void Each_view_of_the_files_on_disk_carries_their_fingerprint_and_a_preview_does_not()
    {
        var session = Session();

        session.View().Fingerprint.Should().Be(session.Fingerprint());
        session.Preview(new TargetColumn("people", "first_name"), "upper(firstName)").View!.Fingerprint.Should().BeNull();
        session.SetColumn(new TargetColumn("people", "first_name"), "upper(firstName)").View!.Fingerprint.Should().Be(session.Fingerprint());
    }
}

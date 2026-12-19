using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>
/// A load merges each table by its key, so rows of one table that share a key could overwrite each other. Each of
/// them is an error and holds its member, in a run in memory and on disk alike; rows with a key of their own load.
/// </summary>
public sealed class TargetKeyTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-target-key");

    private OnboardingInputs Inputs()
    {
        var mapping = Path.Combine(_workspace, "incumbents", "oldclub", "mapping.yaml");
        File.WriteAllText(mapping, File.ReadAllText(mapping).Replace("    key: receipt_number\n", "    key: person_id\n", StringComparison.Ordinal));
        return Workspace.Load(Path.Combine(_workspace, ExampleWorkspace.Onboarding));
    }

    [Fact]
    public void Rows_sharing_a_key_are_each_an_error_and_hold_their_member()
    {
        var run = OnboardingRunner.Run(Inputs(), TimeProvider.System);
        var people = run.Result.Targets.Single(t => t.Table == "people").Rows;
        var payments = run.Result.Targets.Single(t => t.Table == "payments").Rows;

        var shared = payments.Where(r => r.Issues.Any(i => i.Code == "TARGET_KEY_DUPLICATE")).ToList();
        shared.Should().HaveCount(4, "JC0001 and JC0002 each paid twice");
        shared.Should().OnlyContain(r => r.Status == RowStatus.Error && !r.WouldLoad);
        people.Where(r => r.Status == RowStatus.Held).Select(r => r.Values["member_number"]).Should().BeEquivalentTo(["JC0001", "JC0002"]);
        payments.Where(r => r.WouldLoad).Should().OnlyContain(r => r.Issues.Count == 0).And.NotBeEmpty();
        run.Record.IssuesByCode.Should().ContainKey("TARGET_KEY_DUPLICATE").WhoseValue.Should().Be(4);
    }

    [Fact]
    public void A_run_on_disk_finds_the_same_rows()
    {
        using var onDisk = OnboardingRunner.RunOnDisk(Inputs(), TimeProvider.System);
        using var written = new MemoryStream();
        onDisk.WriteResult(written);

        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(written.ToArray()));
        var payments = json.RootElement.GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("table").GetString() == "payments").GetProperty("rows").EnumerateArray();
        payments.Count(r => r.GetProperty("issues").EnumerateArray().Any(i => i.GetProperty("code").GetString() == "TARGET_KEY_DUPLICATE")).Should().Be(4);
        onDisk.Record.IssuesByCode["TARGET_KEY_DUPLICATE"].Should().Be(4);
    }
}

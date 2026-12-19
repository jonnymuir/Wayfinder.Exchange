using AwesomeAssertions;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>An override replaces one cell as the extract is read, and the row carries who decided it.</summary>
public class OverrideTests
{
    private const string Source = """
        key: oldclub
        version: 1
        files:
          members:
            key: memberRef
            columns:
              memberRef: { header: Member Ref }
              fee:    { header: Fee, type: Decimal, required: false }
          payments:
            key: ref
            belongsTo: { members: memberRef }
            columns:
              ref:       { header: Ref }
              memberRef: { header: Member Ref }
              amount:    { header: Amount, type: Decimal }
        """;

    private static SimulationResult Run(string overrides = "", string members = "M1,thirty thousand\nM2,40000\n") =>
        Onboard.Run(
            Source,
            [("members", $"Member Ref,Fee\n{members}"), ("payments", "Ref,Member Ref,Amount\nS1,M1,100\nS2,M2,oops\n")],
            onboardingExtra: overrides == "" ? "" : $"overrides:\n{overrides}").Result.Sources;

    private static string Override(string file, string key, string column, string value) =>
        $"  - {{ file: {file}, key: {key}, column: {column}, value: '{value}', reason: A test override., by: data.officer, on: 2026-12-06 }}\n";

    [Fact]
    public void An_override_replaces_the_cell_and_the_row_carries_who_decided_it()
    {
        var row = Run(Override("members", "M1", "fee", "30000")).Row("members!R2");

        row.Codes().Should().BeEmpty();
        row.Values["fee"].Should().Be(30000m);
        row.Corrections.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Column = "fee", Value = "30000", CorrectedBy = "data.officer" });
    }

    [Fact]
    public void Overriding_a_child_row_releases_its_held_aggregate()
    {
        var before = Run();
        var after = Run(Override("payments", "S2", "amount", "250"));

        before.Row("members!R3").Status.Should().Be(RowStatus.Held);
        after.Row("members!R3").Status.Should().Be(RowStatus.Clean);
        after.Row("payments!R3").Status.Should().Be(RowStatus.Clean);
    }

    [Fact]
    public void An_override_can_fill_a_blank_cell()
    {
        Run(Override("members", "M1", "fee", "1"), members: "M1,\n").Row("members!R2").Values["fee"].Should().Be(1m);
    }

    [Fact]
    public void Rows_without_overrides_carry_none()
    {
        Run().RecordSets.SelectMany(set => set.Rows).Should().OnlyContain(row => row.Corrections == null);
    }
}

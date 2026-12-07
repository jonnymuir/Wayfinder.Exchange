using FluentAssertions;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>A replay after review overlays people's corrections on the source cells, and the rows carry who made them.</summary>
public class CorrectionTests
{
    private const string Blueprint = """
        key: onboarding
        version: 1
        recordSets:
          - key: members
            source: { sheet: Members }
            rowKey: memberRef
            columns:
              - { key: memberRef, header: Member Ref, required: true }
              - { key: salary, header: Salary, type: Decimal, required: true }
          - key: salaries
            source: { sheet: Salary history }
            parent: { recordSet: members, on: memberRef }
            columns:
              - { key: memberRef, header: Member Ref, required: true }
              - { key: amount, header: Amount, type: Decimal, required: true }
        """;

    private static readonly DateTimeOffset At = new(2026, 12, 6, 10, 30, 0, TimeSpan.Zero);

    private static RawBatchSnapshot Workbook() => XlsxSnapshot(
        ("Members", [["Member Ref", "Salary"], ["M1", "thirty thousand"], ["M2", new TestCell { Number = "40000" }]]),
        ("Salary history", [["Member Ref", "Amount"], ["M1", new TestCell { Number = "100" }], ["M2", "oops"]]));

    private static RawBatchSnapshot XlsxSnapshot(params (string Name, TestCell?[][] Rows)[] sheets) =>
        Wayfinder.Exchange.Excel.XlsxSourceReader.Read(new MemoryStream(Workbooks.Build(sheets)));

    private static SimulationResult Replay(params SourceCorrection[] corrections) =>
        BatchSimulator.Simulate(Blueprint, Workbook(), corrections: corrections);

    [Fact]
    public void A_correction_replaces_the_cell_and_the_row_carries_who_made_it()
    {
        var correction = new SourceCorrection("Members!R2", "salary", "30000", "data.officer", At);

        var row = Replay(correction).Row("Members!R2");

        row.Codes().Should().BeEmpty();
        row.Values["salary"].Should().Be(30000m);
        row.Corrections.Should().Equal(correction);
    }

    [Fact]
    public void Corrections_on_several_rows_of_a_sheet_each_apply_to_their_own_row()
    {
        var result = Replay(
            new SourceCorrection("Members!R2", "salary", "30000", "data.officer", At),
            new SourceCorrection("Members!R3", "salary", "45000", "data.officer", At),
            new SourceCorrection("Salary history!R3", "amount", "250", "data.officer", At));

        result.Row("Members!R2").Values["salary"].Should().Be(30000m);
        result.Row("Members!R3").Values["salary"].Should().Be(45000m);
        result.Row("Salary history!R2").Values["amount"].Should().Be(100m);
        result.Row("Salary history!R3").Values["amount"].Should().Be(250m);
    }

    [Fact]
    public void Correcting_a_child_row_releases_its_held_aggregate()
    {
        var before = Replay();
        var after = Replay(new SourceCorrection("Salary history!R3", "amount", "250", "data.officer", At));

        before.Row("Members!R3").Status.Should().Be(RowStatus.Held);
        after.Row("Members!R3").Status.Should().Be(RowStatus.Clean);
        after.Row("Salary history!R3").Status.Should().Be(RowStatus.Clean);
    }

    [Fact]
    public void Clearing_a_required_value_is_reported_like_any_blank()
    {
        Replay(new SourceCorrection("Members!R3", "salary", null, "data.officer", At)).Row("Members!R3").Codes()
            .Should().Contain("REQUIRED_MISSING");
    }

    [Fact]
    public void A_correction_can_fill_a_blank_cell()
    {
        var snapshot = XlsxSnapshot(("Members", [["Member Ref", "Salary"], ["M1", null]]), ("Salary history", [["Member Ref", "Amount"]]));

        var row = BatchSimulator.Simulate(Blueprint, snapshot, corrections: [new SourceCorrection("Members!R2", "salary", "1", "a", At)]).Row("Members!R2");

        row.Values["salary"].Should().Be(1m);
    }

    [Theory]
    [InlineData("Members!R99", "salary")]
    [InlineData("Members!R2", "nosuchcolumn")]
    public void A_correction_the_batch_cannot_apply_rejects_it(string rowKey, string column)
    {
        var result = Replay(new SourceCorrection(rowKey, column, "1", "a", At));

        result.Status.Should().Be(BatchStatus.Rejected);
        result.BatchIssues.Should().ContainSingle(issue => issue.Code == "CORRECTION_NOT_APPLIED" && issue.Cell == rowKey);
    }

    [Fact]
    public void Rows_without_corrections_carry_none()
    {
        Replay().RecordSets.SelectMany(set => set.Rows).Should().OnlyContain(row => row.Corrections == null);
    }
}

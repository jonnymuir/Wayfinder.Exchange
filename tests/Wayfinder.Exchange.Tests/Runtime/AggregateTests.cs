using FluentAssertions;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

public class AggregateTests
{
    private const string Onboarding = """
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
            rules:
              - { code: OVER_SALARY, assert: amount <= parent.salary, message: More than the member's salary. }
        """;

    private static SimulationResult Run(TestCell?[][] members, TestCell?[][] salaries) =>
        Simulate.Xlsx(Onboarding, Workbooks.Build(("Members", members), ("Salary history", salaries)));

    private static TestCell N(string number) => new() { Number = number };

    [Fact]
    public void Each_root_row_and_its_children_form_one_aggregate()
    {
        var result = Run(
            [["Member Ref", "Salary"], ["M1", N("30000")], ["M2", N("40000")]],
            [["Member Ref", "Amount"], ["M2", N("100")], ["M1", N("200")]]);

        result.Row("Salary history!R2").AggregateKey.Should().Be("Members!R3");
        result.Row("Salary history!R3").AggregateKey.Should().Be("Members!R2");
        result.Summary.CommittableAggregates.Should().Be(2);
    }

    [Fact]
    public void One_failing_child_holds_its_whole_aggregate_and_the_root_says_why()
    {
        var result = Run(
            [["Member Ref", "Salary"], ["M1", N("30000")], ["M2", N("40000")]],
            [["Member Ref", "Amount"], ["M1", N("100")], ["M1", "lots"], ["M2", N("100")]]);

        result.Row("Salary history!R3").Status.Should().Be(RowStatus.Error);
        result.Row("Salary history!R2").Status.Should().Be(RowStatus.Held);
        var root = result.Row("Members!R2");
        root.Status.Should().Be(RowStatus.Held);
        root.Issues.Single().Should().BeEquivalentTo(new { Code = "AGGREGATE_HELD", Message = "Held until these rows are fixed: 1 salaries." });
        result.Row("Members!R3").Status.Should().Be(RowStatus.Clean);
        result.Summary.Should().BeEquivalentTo(new { CommittableAggregates = 1, HeldAggregates = 1, HeldRows = 2, ErrorRows = 1 });
    }

    [Fact]
    public void A_child_rule_can_read_its_parent_values()
    {
        var result = Run(
            [["Member Ref", "Salary"], ["M1", N("30000")]],
            [["Member Ref", "Amount"], ["M1", N("30001")]]);

        result.Row("Salary history!R2").Codes().Should().Equal("OVER_SALARY");
    }

    [Fact]
    public void A_child_with_no_parent_is_an_orphan_error_and_belongs_to_no_aggregate()
    {
        var result = Run(
            [["Member Ref", "Salary"], ["M1", N("30000")]],
            [["Member Ref", "Amount"], ["M9", N("100")]]);

        var orphan = result.Row("Salary history!R2");
        orphan.Issues.Single().Should().BeEquivalentTo(new { Code = "ORPHAN_ROW", Cell = "Salary history!A2", RawValue = "M9" });
        orphan.AggregateKey.Should().BeNull();
        result.Row("Members!R2").Status.Should().Be(RowStatus.Clean);
    }

    [Fact]
    public void Duplicate_business_keys_are_errors_and_their_children_are_ambiguous()
    {
        var result = Run(
            [["Member Ref", "Salary"], ["M1", N("30000")], ["M1", N("31000")]],
            [["Member Ref", "Amount"], ["M1", N("100")]]);

        result.Row("Members!R2").Issues.Single().Should().BeEquivalentTo(new { Code = "DUPLICATE_KEY", Cell = "Members!A2", RawValue = "M1" });
        result.Row("Members!R3").Issues.Single().Should().BeEquivalentTo(new { Code = "DUPLICATE_KEY", Cell = "Members!A3", RawValue = "M1" });
        result.Row("Salary history!R2").Issues.Single().Should().BeEquivalentTo(new { Code = "AMBIGUOUS_PARENT", Cell = "Salary history!A2", RawValue = "M1" });
    }

    [Fact]
    public void A_root_row_with_no_business_key_is_an_error_at_its_key_cell()
    {
        var result = Run([["Member Ref", "Salary"], ["M1", N("30000")], [null, N("31000")]], [["Member Ref", "Amount"]]);

        var keyless = result.Row("Members!R3");
        keyless.Codes().Should().Equal("REQUIRED_MISSING", "ROW_KEY_MISSING");
        keyless.Issues[1].Cell.Should().Be("Members!A3");
    }

    [Fact]
    public void A_missing_sheet_rejects_the_batch()
    {
        var result = Simulate.Xlsx(Onboarding, Workbooks.Build(("Members", [["Member Ref", "Salary"]])));

        result.Status.Should().Be(BatchStatus.Rejected);
        result.BatchIssues.Single().Code.Should().Be("SHEET_MISSING");
    }

    [Fact]
    public void Formula_and_error_cells_are_reported_at_their_cell()
    {
        var result = Run(
            [["Member Ref", "Salary"], ["M1", new TestCell { Number = "30000", Formula = "B9*12" }], ["M2", new TestCell { Error = "#REF!" }]],
            [["Member Ref", "Amount"]]);

        result.Row("Members!R2").Issues.Single().Should().BeEquivalentTo(new { Code = "FORMULA_VALUE", Cell = "Members!B2" });
        result.Row("Members!R3").Issues.Single().Should().BeEquivalentTo(new { Code = "CELL_ERROR", Cell = "Members!B3", RawValue = "#REF!" });
    }
}

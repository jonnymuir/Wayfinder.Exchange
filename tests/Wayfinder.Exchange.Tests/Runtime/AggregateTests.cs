using FluentAssertions;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>A member and every row that belongs to them form one aggregate, which loads whole or not at all.</summary>
public class AggregateTests
{
    private const string Source = """
        key: scheme
        version: 1
        files:
          members:
            key: memberRef
            columns:
              memberRef: { header: Member Ref }
              salary:    { header: Salary, type: Decimal }
          salaries:
            belongsTo: { members: memberRef }
            columns:
              memberRef: { header: Member Ref }
              amount:    { header: Amount, type: Decimal }
        """;

    private static SimulationResult Run(string members, string salaries) =>
        Onboard.Read(Source, ("members", $"Member Ref,Salary\n{members}"), ("salaries", $"Member Ref,Amount\n{salaries}"));

    [Fact]
    public void Each_root_row_and_its_children_form_one_aggregate()
    {
        var result = Run("M1,30000\nM2,40000\n", "M2,100\nM1,200\n");

        result.Row("salaries!R2").AggregateKey.Should().Be("members!R3");
        result.Row("salaries!R3").AggregateKey.Should().Be("members!R2");
        result.Summary.CommittableAggregates.Should().Be(2);
    }

    [Fact]
    public void One_failing_child_holds_its_whole_aggregate_and_the_root_says_why()
    {
        var result = Run("M1,30000\nM2,40000\n", "M1,100\nM1,lots\nM2,100\n");

        result.Row("salaries!R3").Status.Should().Be(RowStatus.Error);
        result.Row("salaries!R2").Status.Should().Be(RowStatus.Held);
        var root = result.Row("members!R2");
        root.Status.Should().Be(RowStatus.Held);
        root.Issues.Single().Should().BeEquivalentTo(new { Code = "AGGREGATE_HELD", Message = "Held until these rows are fixed: 1 salaries." });
        result.Row("members!R3").Status.Should().Be(RowStatus.Clean);
        result.Summary.Should().BeEquivalentTo(new { CommittableAggregates = 1, HeldAggregates = 1, HeldRows = 2, ErrorRows = 1 });
    }

    [Fact]
    public void A_child_with_no_parent_is_an_orphan_error_and_belongs_to_no_aggregate()
    {
        var result = Run("M1,30000\n", "M9,100\n");

        var orphan = result.Row("salaries!R2");
        orphan.Issues.Single().Should().BeEquivalentTo(new { Code = "ORPHAN_ROW", Cell = "salaries!A2", RawValue = "M9" });
        orphan.AggregateKey.Should().BeNull();
        result.Row("members!R2").Status.Should().Be(RowStatus.Clean);
    }

    [Fact]
    public void Duplicate_business_keys_are_errors_and_their_children_are_ambiguous()
    {
        var result = Run("M1,30000\nM1,31000\n", "M1,100\n");

        result.Row("members!R2").Issues.Single().Should().BeEquivalentTo(new { Code = "DUPLICATE_KEY", Cell = "members!A2", RawValue = "M1" });
        result.Row("members!R3").Issues.Single().Should().BeEquivalentTo(new { Code = "DUPLICATE_KEY", Cell = "members!A3", RawValue = "M1" });
        result.Row("salaries!R2").Issues.Single().Should().BeEquivalentTo(new { Code = "AMBIGUOUS_PARENT", Cell = "salaries!A2", RawValue = "M1" });
    }

    [Fact]
    public void A_root_row_with_no_business_key_is_an_error_at_its_key_cell()
    {
        var keyless = Run("M1,30000\n,31000\n", "").Row("members!R3");

        keyless.Codes().Should().Equal("REQUIRED_MISSING", "ROW_KEY_MISSING");
        keyless.Issues[1].Cell.Should().Be("members!A3");
    }
}

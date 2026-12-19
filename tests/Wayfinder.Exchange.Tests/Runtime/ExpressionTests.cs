using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>A mapping's columns and rules use the whole calculation language: dates, text, and the source profile's lookups.</summary>
public class ExpressionTests
{
    private const string Source = """
        key: oldclub
        version: 1
        files:
          members:
            key: name
            columns:
              name: { header: Name }
              ref:  { header: Ref, required: false }
              code: { header: Status }
              born: { header: Born, type: Date, formats: [dd/MM/yyyy] }
        lookups:
          status: { A: Active, D: Deferred }
        """;

    private static TargetRow Row(string columns, string rules = "", string csv = "Name,Ref,Status,Born\nAda Lovelace,42,D,10/12/1815\n")
    {
        var mapping = $"""
            key: m
            version: 1
            source: source.yaml
            targets:
              members:
                from: members
                key: name
                columns:
                  name: name
            {columns}
            {rules}
            """;
        return Onboard.Run(Source, [("members", csv)], mapping).Result.Targets.Single().Rows.Single();
    }

    [Fact]
    public void A_date_column_is_a_date_in_expressions_so_rules_can_compare_and_derive_dates()
    {
        var row = Row(
            "      review: addYears(born, 200)\n      born_on: born",
            "rules:\n  - { on: members, code: BORN_TOO_EARLY, assert: 'born_on >= date(1900, 1, 1)', message: Born before 1900. }");

        row.Values["review"].Should().Be(new DateOnly(2015, 12, 10));
        row.Issues.Select(i => i.Code).Should().Equal("BORN_TOO_EARLY");
    }

    [Fact]
    public void Text_functions_work_on_columns()
    {
        Row("      padded: \"padLeft(ref, 6, '0')\"").Values["padded"].Should().Be("000042");
    }

    [Fact]
    public void An_expression_can_look_codes_up_in_the_source_profiles_lookups()
    {
        Row("      label: lookup(status, code)").Values["label"].Should().Be("Deferred");
    }

    [Fact]
    public void An_expression_that_handles_blanks_itself_runs_even_when_a_value_is_blank()
    {
        var row = Row("      shown: coalesce(ref, name)\n      skipped: concat(ref, name)", csv: "Name,Ref,Status,Born\nAda Lovelace,,D,10/12/1815\n");

        row.Values["shown"].Should().Be("Ada Lovelace");
        row.Values["skipped"].Should().BeNull("an expression that does not handle blanks is still skipped");
    }
}

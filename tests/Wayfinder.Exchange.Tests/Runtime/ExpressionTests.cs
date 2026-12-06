using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>Derived values and rules use the whole calculation language: dates, text, the blueprint's lookups and function packs.</summary>
public class ExpressionTests
{
    private static string Blueprint(string derived, string rules = "", string requires = "") => $$"""
        key: members
        version: 1
        {{requires}}
        lookups:
          status: { values: { A: Active, D: Deferred } }
        recordSets:
          - key: members
            columns:
              - { key: name, header: Name }
              - { key: ref, header: Ref }
              - { key: code, header: Status }
              - { key: born, header: Born, type: Date, formats: [dd/MM/yyyy] }
            derived:
        {{derived}}
        {{rules}}
        """;

    private const string Csv = "Name,Ref,Status,Born\nAda Lovelace,42,D,10/12/1815\n";

    private static SimulatedRow Row(string yaml, CalculationFunctionRegistry? functions = null, string csv = Csv) =>
        BatchSimulator.Simulate(yaml, CsvSourceReader.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(csv))), functions)
            .RecordSets.Single().Rows.Single();

    [Fact]
    public void A_date_column_is_a_date_in_expressions_so_rules_can_compare_and_derive_dates()
    {
        var row = Row(Blueprint(
            "      - { key: review, expression: 'addYears(born, 200)' }",
            "    rules:\n      - { code: BORN_TOO_EARLY, assert: 'born >= date(1900, 1, 1)', message: Born before 1900. }"));

        row.Values["review"].Should().Be(new DateOnly(2015, 12, 10));
        row.Codes().Should().Equal("BORN_TOO_EARLY");
    }

    [Fact]
    public void Text_functions_work_on_columns()
    {
        Row(Blueprint("      - { key: padded, expression: \"padLeft(ref, 6, '0')\" }")).Values["padded"].Should().Be("000042");
    }

    [Fact]
    public void An_expression_can_look_codes_up_in_the_blueprints_lookups()
    {
        Row(Blueprint("      - { key: label, expression: 'lookup(status, code)' }")).Values["label"].Should().Be("Deferred");
    }

    [Fact]
    public void An_expression_that_handles_blanks_itself_runs_even_when_a_value_is_blank()
    {
        var row = Row(Blueprint(
            "      - { key: shown, expression: 'coalesce(ref, name)' }\n      - { key: skipped, expression: 'concat(ref, name)' }",
            "    rules:\n      - { code: REF_NEEDED, assert: 'not isBlank(ref)', message: Give a reference. }"),
            csv: "Name,Ref,Status,Born\nAda Lovelace,,D,10/12/1815\n");

        row.Values["shown"].Should().Be("Ada Lovelace");
        row.Values["skipped"].Should().BeNull("an expression that does not handle blanks is still skipped");
        row.Codes().Should().Equal("REF_NEEDED");
    }

    [Fact]
    public void A_declared_function_pack_the_host_installed_can_be_called()
    {
        var yaml = Blueprint("      - { key: initials, expression: 'demo.initials(name)' }", requires: "requires: [{ pack: demo, version: 1 }]");

        Row(yaml, CalculationFunctionRegistry.Create([new InitialsPack()])).Values["initials"].Should().Be("AL");
    }

    [Theory]
    [InlineData("      - { key: x, expression: 'rond(1)' }", "", "UNKNOWN_FUNCTION")]
    [InlineData("      - { key: x, expression: 'demo.initials(name)' }", "", "PACK_NOT_REQUIRED")]
    [InlineData("      - { key: x, expression: 'lookup(nosuch, code)' }", "", "UNKNOWN_LOOKUP")]
    [InlineData("      - { key: x, expression: 'demo.initials(name)' }", "requires: [{ pack: demo, version: 2 }]", "PACK_UNAVAILABLE")]
    [InlineData("      - { key: x, expression: '1' }", "requires: [{ pack: other, version: 1 }]", "PACK_UNAVAILABLE")]
    public void A_function_the_host_cannot_run_is_a_blueprint_error_found_before_any_row(string derived, string requires, string code)
    {
        var blueprint = MappingBlueprintYaml.Deserialize(Blueprint(derived, requires: requires));

        MappingBlueprintValidator.Validate(blueprint, CalculationFunctionRegistry.Create([new InitialsPack()]))
            .Select(d => d.Code).Should().Contain(code);
    }

    [Fact]
    public void Without_the_pack_installed_a_blueprint_that_requires_it_does_not_validate()
    {
        var blueprint = MappingBlueprintYaml.Deserialize(
            Blueprint("      - { key: initials, expression: 'demo.initials(name)' }", requires: "requires: [{ pack: demo, version: 1 }]"));

        MappingBlueprintValidator.Validate(blueprint).Should().ContainSingle(d => d.Code == "PACK_UNAVAILABLE")
            .Which.Path.Should().Be("requires[0]");
    }
}

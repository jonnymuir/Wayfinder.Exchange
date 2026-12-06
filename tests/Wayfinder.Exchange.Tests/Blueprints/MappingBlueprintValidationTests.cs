using FluentAssertions;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Tests.Blueprints;

public class MappingBlueprintValidationTests
{
    private static IEnumerable<string> CodesFor(string yaml) =>
        MappingBlueprintValidator.Validate(MappingBlueprintYaml.Deserialize(yaml)).Select(d => d.Code);

    private const string Valid = """
        key: members
        version: 1
        recordSets:
          - key: members
            source: { sheet: Members }
            rowKey: memberRef
            columns:
              - { key: memberRef, header: Member Ref, required: true }
              - { key: salary, header: Salary, type: Decimal }
            derived:
              - { key: monthly, expression: 'round(salary / 12, 2)' }
          - key: salaries
            source: { sheet: Salary history }
            parent: { recordSet: members, on: memberRef }
            columns:
              - { key: memberRef, header: Member Ref }
              - { key: amount, header: Amount, type: Decimal }
            rules:
              - { code: OVER_SALARY, assert: amount <= parent.salary, message: More than the salary. }
        """;

    [Fact]
    public void A_well_formed_blueprint_has_no_diagnostics()
    {
        CodesFor(Valid).Should().BeEmpty();
    }

    [Fact]
    public void The_example_blueprint_is_valid()
    {
        CodesFor(File.ReadAllText(Path.Combine("examples", "contributions", "contributions.yaml"))).Should().BeEmpty();
    }

    [Theory]
    [InlineData("rowKey: memberRef", "rowKey: nope", "UNKNOWN_ROW_KEY")]
    [InlineData("parent: { recordSet: members, on: memberRef }", "parent: { recordSet: nobody, on: memberRef }", "UNKNOWN_PARENT")]
    [InlineData("parent: { recordSet: members, on: memberRef }", "parent: { recordSet: members, on: nope }", "UNKNOWN_PARENT_COLUMN")]
    [InlineData("{ key: salary, header: Salary, type: Decimal }", "{ key: memberRef, header: Salary, type: Decimal }", "DUPLICATE_COLUMN_KEY")]
    [InlineData("{ key: salary, header: Salary, type: Decimal }", "{ key: salary, header: Member Ref, type: Decimal }", "DUPLICATE_COLUMN_HEADER")]
    [InlineData("{ key: salary, header: Salary, type: Decimal }", "{ key: salary, header: Salary, type: Date }", "DATE_FORMATS_MISSING")]
    [InlineData("{ key: salary, header: Salary, type: Decimal }", "{ key: salary, header: Salary, pattern: '(' }", "INVALID_PATTERN")]
    [InlineData("{ key: salary, header: Salary, type: Decimal }", "{ key: salary, header: Salary, lookup: nope }", "UNKNOWN_LOOKUP")]
    [InlineData("round(salary / 12, 2)", "round(salary / 12", "INVALID_EXPRESSION")]
    [InlineData("round(salary / 12, 2)", "round(wage / 12, 2)", "UNKNOWN_NAME")]
    [InlineData("amount <= parent.salary", "amount <= parent.wage", "UNKNOWN_NAME")]
    [InlineData("{ key: monthly,", "{ key: salary,", "DUPLICATE_NAME")]
    [InlineData("source: { sheet: Salary history }", "source: { sheet: Members }", "DUPLICATE_SOURCE_SHEET")]
    [InlineData("source: { sheet: Members }", "source: { sheet: Members, headerRow: 0 }", "HEADER_ROW_INVALID")]
    [InlineData("version: 1", "version: 0", "VERSION_INVALID")]
    public void Each_structural_problem_has_a_stable_code(string find, string replace, string code)
    {
        Valid.Should().Contain(find);

        CodesFor(Valid.Replace(find, replace, StringComparison.Ordinal)).Should().Contain(code);
    }

    [Fact]
    public void A_parent_must_be_declared_before_its_children_and_have_a_row_key()
    {
        const string yaml = """
            key: k
            version: 1
            recordSets:
              - key: child
                source: { sheet: A }
                parent: { recordSet: root, on: ref }
                columns: [{ key: ref, header: Ref }]
              - key: root
                source: { sheet: B }
                columns: [{ key: ref, header: Ref }]
            """;

        CodesFor(yaml).Should().Contain(["PARENT_DECLARED_LATER", "PARENT_WITHOUT_ROW_KEY"]);
    }

    [Fact]
    public void A_default_fallback_needs_a_default()
    {
        const string yaml = """
            key: k
            version: 1
            lookups: { gender: { values: { M: Male } } }
            recordSets:
              - key: people
                columns: [{ key: g, header: G, lookup: gender, onUnmapped: Default }]
            """;

        CodesFor(yaml).Should().Equal("DEFAULT_MISSING");
    }

    [Fact]
    public void Anchors_and_aliases_are_refused()
    {
        const string yaml = """
            key: &name k
            version: 1
            title: *name
            """;

        var act = () => MappingBlueprintYaml.Deserialize(yaml);

        act.Should().Throw<MappingBlueprintYamlException>().WithMessage("*Anchors and aliases*");
    }

    [Fact]
    public void Unknown_keys_are_reported_with_their_position()
    {
        var act = () => MappingBlueprintYaml.Deserialize("key: k\nversion: 1\nrecordSet: []\n");

        act.Should().Throw<MappingBlueprintYamlException>().WithMessage("Line 3*");
    }

    [Fact]
    public void A_blueprint_round_trips_through_yaml()
    {
        var blueprint = MappingBlueprintYaml.Deserialize(Valid);

        var again = MappingBlueprintYaml.Deserialize(MappingBlueprintYaml.Serialize(blueprint));

        MappingBlueprintYaml.Serialize(again).Should().Be(MappingBlueprintYaml.Serialize(blueprint));
        again.RecordSets[1].Rules.Single().Assert.Should().Be("amount <= parent.salary");
    }
}

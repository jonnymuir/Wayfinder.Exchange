using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>
/// What a target table's columns can be filled from, for the workbench's completions and an authoring
/// agent: every name offered is one the projection actually resolves.
/// </summary>
public class ColumnChoicesTests
{
    private static readonly OnboardingInputs Inputs = Workspace.Load(Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml"));

    private static IReadOnlyList<ColumnChoice> For(string table, OnboardingInputs? inputs = null)
    {
        inputs ??= Inputs;
        return ColumnChoices.For(
            table,
            WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile"),
            WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping"),
            WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding"));
    }

    [Fact]
    public void A_table_can_use_its_source_rows_columns_named_with_the_file_header_and_type()
    {
        For("people").Where(choice => choice.Kind == ColumnChoiceKind.Field).Should().ContainEquivalentOf(
            new ColumnChoice("dateOfBirth", ColumnChoiceKind.Field, "members.csv: Date of Birth (Date)"));
        For("people").Where(choice => choice.Kind == ColumnChoiceKind.Field).Select(choice => choice.Name).Should().Equal(
            "memberNo", "firstName", "surname", "dateOfBirth", "joined", "grade", "email");
    }

    [Fact]
    public void A_table_whose_rows_belong_to_another_file_can_use_that_files_columns_by_dotted_name()
    {
        For("addresses").Where(choice => choice.Kind == ColumnChoiceKind.ParentField).Select(choice => choice.Name)
            .Should().Contain(["members.firstName", "members.dateOfBirth"]);
        For("people").Should().NotContain(choice => choice.Kind == ColumnChoiceKind.ParentField);
    }

    [Fact]
    public void The_onboardings_constants_are_offered_with_their_values()
    {
        For("people").Should().ContainEquivalentOf(new ColumnChoice("clubId", ColumnChoiceKind.Constant, "constant: 42"));
    }

    [Fact]
    public void References_are_offered_to_each_other_table_by_the_column_that_holds_its_key()
    {
        For("payments").Where(choice => choice.Kind == ColumnChoiceKind.Reference).Select(choice => choice.Name)
            .Should().Contain("people(memberNo)").And.NotContain(name => name.StartsWith("payments(", StringComparison.Ordinal));
        For("memberships").Should().ContainEquivalentOf(
            new ColumnChoice("people(memberNo)", ColumnChoiceKind.Reference, "the people row for this row's memberNo"));
    }

    [Fact]
    public void Every_reference_offered_is_one_the_mapping_treats_as_a_reference()
    {
        var mapping = WorkspaceYaml.Deserialize<OnboardingMapping>(Inputs.MappingYaml, "mapping");

        foreach (var table in mapping.Targets.Keys)
        {
            foreach (var choice in For(table).Where(choice => choice.Kind == ColumnChoiceKind.Reference))
            {
                TargetReferences.IsReference(choice.Name, mapping.Targets, out _, out _).Should().BeTrue(choice.Name);
            }
        }
    }

    [Fact]
    public void Every_name_offered_fills_a_column_when_the_onboarding_runs()
    {
        var yaml = Inputs.MappingYaml;
        foreach (var choice in For("addresses").Where(choice => choice.Kind != ColumnChoiceKind.Reference))
        {
            yaml = YamlText.AddValue(yaml, ["targets", "addresses", "columns"], $"try_{choice.Name.Replace('.', '_')}", choice.Name);
        }

        var run = OnboardingRunner.Run(Inputs with { MappingYaml = yaml }, TimeProvider.System);

        var addresses = run.Result.Targets.Single(table => table.Table == "addresses").Rows;
        addresses.Should().NotBeEmpty();
        addresses.SelectMany(row => row.Issues).Should().NotContain(issue => issue.Code == "TARGET_EXPRESSION_FAILED");
    }

    [Fact]
    public void An_unknown_table_has_nothing_to_offer()
    {
        For("nosuch").Should().BeEmpty();
    }
}

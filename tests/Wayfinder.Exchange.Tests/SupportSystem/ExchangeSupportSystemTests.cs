using FluentAssertions;
using Wayfinder.Exchange.SupportSystem;

namespace Wayfinder.Exchange.Tests.SupportSystem;

/// <summary>Each published mapping blueprint becomes a simulate and a commit capability shaped by its record sets.</summary>
public class ExchangeSupportSystemTests
{
    private static string Blueprint(string columnKey = "memberRef") => $$"""
        key: onboarding
        version: 1
        recordSets:
          - key: members
            source: { sheet: Members }
            rowKey: {{columnKey}}
            columns:
              - { key: {{columnKey}}, header: Member Ref }
          - key: salaries
            source: { sheet: Salaries }
            parent: { recordSet: members, on: memberRef }
            columns:
              - { key: memberRef, header: Member Ref }
        """;

    [Fact]
    public void Each_blueprint_gets_a_simulate_and_a_commit_capability_with_a_review_file_and_dataset_per_record_set()
    {
        var descriptor = ExchangeSupportSystem.Describe(new ExchangeBlueprintCatalog([Blueprint()]).Blueprints);

        descriptor.Capabilities.Select(c => c.Key).Should().Equal("simulate-onboarding", "commit-onboarding");
        var simulate = descriptor.Capabilities[0];
        simulate.Inputs.Select(i => i.Key).Should().Equal("file", "membersDataset", "salariesDataset");
        simulate.Outputs.Select(o => o.Key).Should().Contain(["membersResponseFile", "salariesResponseFile", "pendingInserts"]);
        simulate.Outcomes.Select(o => o.Key).Should().Equal("simulated", "rejected");
    }

    [Theory]
    [InlineData("errors")]
    [InlineData("rowKey")]
    public void A_blueprint_using_a_review_file_column_name_cannot_be_published(string columnKey)
    {
        var act = () => new ExchangeBlueprintCatalog([Blueprint(columnKey)]);

        act.Should().Throw<ArgumentException>().WithMessage($"*'{columnKey}' is reserved*");
    }

    [Fact]
    public void Two_blueprints_with_one_key_cannot_both_be_published()
    {
        var act = () => new ExchangeBlueprintCatalog([Blueprint(), Blueprint()]);

        act.Should().Throw<ArgumentException>().WithMessage("*more than one mapping blueprint is called 'onboarding'*");
    }
}

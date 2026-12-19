using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>A key a workspace file does not have is reported in the file's own terms, with the keys it can have there.</summary>
public sealed class WorkspaceYamlTests
{
    private const string Onboarding = "key: juggling-licences\nversion: 1\nmapping: m.yaml\nfiles: { holders: holders.csv }\n";

    private static string Problem(string yaml)
    {
        var act = () => WorkspaceYaml.Deserialize<OnboardingDefinition>(yaml, "onboarding");
        return act.Should().Throw<WorkspaceYamlException>().Which.Message;
    }

    [Fact]
    public void A_comma_inside_braces_that_ends_a_value_early_is_explained()
    {
        var message = Problem(Onboarding + "overrides:\n  - { file: holders, key: H00031, column: dob, value: 13/02/1971, reason: Confirmed by the licensing team, per the handover note., by: S. Rahman, on: 2026-11-28 }\n");

        message.Should().StartWith("The onboarding, line 6, column ")
            .And.Contain("'per the handover note.' is not a key here; the keys are file, key, column, value, reason, by, on.")
            .And.Contain("inside { } a comma ends a value, so quote a value that has one.")
            .And.NotContain("Wayfinder.Exchange");
    }

    [Fact]
    public void A_misspelt_key_lists_the_keys_without_the_comma_hint()
    {
        var message = Problem(Onboarding + "controls:\n  - { name: Licence holders, rows: licence_holder, expected: 300 }\n");

        message.Should().Contain("'expected' is not a key here; the keys are ").And.Contain("expect").And.NotContain("comma");
    }
}

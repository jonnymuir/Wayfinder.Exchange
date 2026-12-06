using FluentAssertions;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>Changing one value leaves every other character of the file as it was.</summary>
public class YamlTextTests
{
    private const string Mapping = """
        key: m   # the mapping
        targets:
          people:
            from: members
            columns:
              first_name:    trim(firstName)   # tidy
              status:        "'Active'"
          other:
            columns:
              first_name: x
        rules:
          - { on: people, code: A, assert: "a > 1" }
        """;

    [Fact]
    public void Only_the_value_at_the_path_changes()
    {
        var changed = YamlText.ReplaceValue(Mapping, ["targets", "people", "columns", "first_name"], "upper(trim(firstName))");

        changed.Should().Be(Mapping.Replace("first_name:    trim(firstName)", "first_name:    upper(trim(firstName))", StringComparison.Ordinal));
    }

    [Fact]
    public void A_value_that_is_not_safely_plain_is_double_quoted()
    {
        var changed = YamlText.ReplaceValue(Mapping, ["targets", "people", "columns", "status"], "'Lapsed: \"old\"'");

        changed.Should().Contain("status:        \"'Lapsed: \\\"old\\\"'\"");
        WorkspaceYaml.Deserialize<OnboardingMapping>(changed, "mapping").Targets["people"].Columns["status"].Should().Be("'Lapsed: \"old\"'");
    }

    [Fact]
    public void A_value_after_a_sequence_and_in_a_later_branch_is_found()
    {
        YamlText.ReplaceValue(Mapping, ["targets", "other", "columns", "first_name"], "y").Should().Contain("first_name: y").And.Contain("trim(firstName)");
        YamlText.ReplaceValue(Mapping, ["key"], "n").Should().StartWith("key: n   # the mapping");
    }

    [Fact]
    public void A_path_with_no_value_is_refused()
    {
        FluentActions.Invoking(() => YamlText.ReplaceValue(Mapping, ["targets", "people", "columns", "missing"], "x")).Should().Throw<KeyNotFoundException>();
        FluentActions.Invoking(() => YamlText.ReplaceValue(Mapping, ["targets", "people"], "x")).Should().Throw<KeyNotFoundException>();
    }
}

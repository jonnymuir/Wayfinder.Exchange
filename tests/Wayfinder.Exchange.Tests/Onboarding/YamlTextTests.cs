using AwesomeAssertions;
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

    [Fact]
    public void An_added_value_goes_on_a_new_line_after_the_last_key_indented_the_same()
    {
        var changed = YamlText.AddValue(Mapping, ["targets", "people", "columns"], "phone", "trim(phone)");

        changed.Should().Be(Mapping.Replace(
            "      status:        \"'Active'\"\n", "      status:        \"'Active'\"\n      phone: trim(phone)\n", StringComparison.Ordinal));
        WorkspaceYaml.Deserialize<OnboardingMapping>(changed, "mapping").Targets["people"].Columns.Keys.Should().Equal("first_name", "status", "phone");
    }

    [Fact]
    public void A_removed_value_takes_its_whole_line_and_nothing_else()
    {
        var changed = YamlText.RemoveValue(Mapping, ["targets", "people", "columns", "first_name"]);

        changed.Should().Be(Mapping.Replace("      first_name:    trim(firstName)   # tidy\n", "", StringComparison.Ordinal));
    }

    [Fact]
    public void A_key_already_there_or_a_flow_mapping_is_refused()
    {
        FluentActions.Invoking(() => YamlText.AddValue(Mapping, ["targets", "people", "columns"], "status", "x")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => YamlText.RemoveValue("a: { b: 1, c: 2 }\n", ["a", "b"])).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => YamlText.AddValue(Mapping, ["targets", "nobody", "columns"], "x", "y")).Should().Throw<KeyNotFoundException>();
    }

    private static readonly (string, string)[] Item = [("file", "members"), ("key", "JC0007"), ("value", "true")];

    [Fact]
    public void An_item_goes_after_the_last_item_of_the_list_indented_as_they_are()
    {
        var yaml = "key: a\noverrides:\n    - file: payments\n      key: R1\n\ncontrols: []\n";

        YamlList.AppendItem(yaml, "overrides", Item).Should().Be(
            "key: a\noverrides:\n    - file: payments\n      key: R1\n    - file: members\n      key: JC0007\n      value: \"true\"\n\ncontrols: []\n");
    }

    [Theory]
    [InlineData("key: a\n", "key: a\noverrides:\n  - file: members\n    key: JC0007\n    value: \"true\"\n")]
    [InlineData("key: a\noverrides: []\nb: 1\n", "key: a\noverrides:\n  - file: members\n    key: JC0007\n    value: \"true\"\nb: 1\n")]
    public void A_document_without_the_list_or_with_an_empty_one_gains_it(string yaml, string expected)
    {
        YamlList.AppendItem(yaml, "overrides", Item).Should().Be(expected);
    }

    [Fact]
    public void A_list_written_in_flow_style_is_changed_in_the_file()
    {
        FluentActions.Invoking(() => YamlList.AppendItem("overrides: [{ file: a }]\n", "overrides", Item)).Should().Throw<InvalidOperationException>();
    }
}


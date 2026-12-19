using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>Replacing the value at a path, whatever its shape, leaves every other character of the file as it was.</summary>
public sealed class YamlNodeTextTests
{
    private const string Source = """
        key: oldclub   # the export
        files:
          members:
            key: memberNo
            columns:
              memberNo:    { header: Member No, pattern: '^JC[0-9]{4}$' }
              dateOfBirth: { header: Date of Birth, type: Date, formats: [dd/MM/yyyy] }   # UK dates
              email:
                header: Email
                required: false
              grade:       { header: Grade, lookup: grades }
        lookups:
          grades: { B: Beginner }

        """;

    private static readonly string[] DateOfBirth = ["files", "members", "columns", "dateOfBirth"];

    [Fact]
    public void A_flow_mapping_is_replaced_on_its_line_and_its_comment_and_alignment_stay()
    {
        var changed = YamlNodeText.Replace(Source, DateOfBirth, "{ header: Born, type: Date, formats: [yyyy-MM-dd] }");

        changed.Should().Be(Source.Replace("{ header: Date of Birth, type: Date, formats: [dd/MM/yyyy] }", "{ header: Born, type: Date, formats: [yyyy-MM-dd] }", StringComparison.Ordinal));
    }

    [Fact]
    public void A_mapping_written_as_a_block_is_replaced_whole_and_the_next_key_stays()
    {
        var changed = YamlNodeText.Replace(Source, ["files", "members", "columns", "email"], "{ header: Email }");

        changed.Should().Be(Source.Replace("    email:\n        header: Email\n        required: false\n", "    email: { header: Email }\n", StringComparison.Ordinal));
        WorkspaceYaml.Deserialize<SourceProfile>(changed, "source profile").Files["members"].Columns["grade"].Lookup.Should().Be("grades");
    }

    [Fact]
    public void A_single_value_and_a_list_can_be_replaced_too()
    {
        YamlNodeText.Replace(Source, ["files", "members", "key"], "grade").Should().Be(Source.Replace("key: memberNo", "key: grade", StringComparison.Ordinal));
        YamlNodeText.Replace(Source, [.. DateOfBirth, "formats"], "[d/M/yyyy]").Should().Be(Source.Replace("[dd/MM/yyyy]", "[d/M/yyyy]", StringComparison.Ordinal));
    }

    [Fact]
    public void A_path_with_nothing_at_it_is_refused()
    {
        var act = () => YamlNodeText.Replace(Source, ["files", "members", "columns", "phone"], "{ header: Phone }");

        act.Should().Throw<KeyNotFoundException>().WithMessage("*files / members / columns / phone*");
    }

    [Theory]
    [InlineData("Surname", "Surname")]
    [InlineData("Address, line 1", "\"Address, line 1\"")]
    [InlineData("true", "\"true\"")]
    [InlineData("^JC[0-9]{4}$", "\"^JC[0-9]{4}$\"")]
    public void A_value_in_a_flow_mapping_is_quoted_when_a_comma_or_anything_else_would_change_it(string value, string written)
    {
        YamlNodeText.Quote(value).Should().Be(written);
    }

    [Fact]
    public void A_flow_mapping_is_written_with_its_lists_and_reads_back_as_written()
    {
        var text = YamlNodeText.FlowMapping([("header", YamlNodeText.Quote("Paid, on")), ("type", "Date"), ("formats", YamlNodeText.FlowList(["dd/MM/yyyy", "d/M/yyyy"])), ("required", "false")]);

        text.Should().Be("{ header: \"Paid, on\", type: Date, formats: [dd/MM/yyyy, d/M/yyyy], required: false }");
        var column = WorkspaceYaml.Deserialize<SourceProfile>($"key: k\nversion: 1\nfiles:\n  f:\n    columns:\n      c: {text}\n", "source profile").Files["f"].Columns["c"];
        (column.Header, column.Formats.Count, column.Required).Should().Be(("Paid, on", 2, false));
    }
}

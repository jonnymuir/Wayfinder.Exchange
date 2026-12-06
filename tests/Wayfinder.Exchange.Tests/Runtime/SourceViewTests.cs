using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>What a reviewer sees: the raw source text of each cell, with corrections applied, keyed like the simulated rows.</summary>
public class SourceViewTests
{
    private const string Yaml = """
        key: people
        version: 1
        recordSets:
          - key: people
            columns:
              - { key: name, header: Name }
              - { key: pay, header: Pay, type: Decimal }
        """;

    private static RawBatchSnapshot Csv(string text) => CsvSourceReader.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void It_gives_raw_text_keyed_like_the_rows_with_corrections_applied()
    {
        var view = SourceView.Of(
            MappingBlueprintYaml.Deserialize(Yaml),
            Csv("Name,Pay,Extra\nAda,1 000,x\nBob,,y\n"),
            [new SourceCorrection("R2", "pay", "1000", "a", DateTimeOffset.UnixEpoch)]);

        view["people"]["R2"].Should().Equal(new Dictionary<string, string> { ["name"] = "Ada", ["pay"] = "1000" });
        view["people"]["R3"].Should().Equal(new Dictionary<string, string> { ["name"] = "Bob" });
    }

    [Fact]
    public void A_record_set_whose_headers_are_missing_has_no_rows()
    {
        SourceView.Of(MappingBlueprintYaml.Deserialize(Yaml), Csv("Wrong\nx\n"))["people"].Should().BeEmpty();
    }
}

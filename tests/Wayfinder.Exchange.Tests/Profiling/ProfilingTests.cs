using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Profiling;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Profiling;

/// <summary>A profile shows a file's shape, not its people: values are masked unless raw values were allowed.</summary>
public class ProfilingTests
{
    private static readonly RawBatchSnapshot Contributions =
        CsvSourceReader.Read(File.OpenRead(Path.Combine("examples", "contributions", "contributions.csv")));

    [Theory]
    [InlineData("QQ123456A", "AA999999A")]
    [InlineData("31/03/2026", "99/99/9999")]
    [InlineData("Ada Lovelace", "Aaa Aaaaaaaa")]
    [InlineData("2,750.00", "9,999.99")]
    public void A_masked_value_keeps_its_shape_but_not_its_content(string value, string masked)
    {
        ValueMask.Mask(value).Should().Be(masked);
    }

    [Fact]
    public void The_profile_suggests_the_header_row_below_a_title_and_profiles_each_column()
    {
        var sheet = SourceProfiler.Profile(Contributions).Sheets.Single();

        sheet.SuggestedHeaderRow.Should().Be(3);
        sheet.RowCount.Should().Be(10);
        var nino = sheet.Columns.Single(column => column.Header == "NI Number");
        nino.Filled.Should().Be(7);
        nino.Samples.Should().OnlyContain(sample => sample.StartsWith("AA99999", StringComparison.Ordinal));
        sheet.Columns.Single(column => column.Header == "Pay Date").Kinds.Should().ContainKey("date (99/99/9999)").WhoseValue.Should().Be(7);
        sheet.Columns.Single(column => column.Header == "Pensionable Pay").Kinds
            .Should().Contain(new KeyValuePair<string, int>("decimal", 6)).And.Contain(new KeyValuePair<string, int>("text", 1));
    }

    [Fact]
    public void No_raw_value_appears_in_a_masked_profile()
    {
        var profile = SourceProfiler.Profile(Contributions);
        var everything = string.Join("|", profile.Sheets.SelectMany(s => s.FirstRows.SelectMany(r => r)).Concat(profile.Sheets.SelectMany(s => s.Columns.SelectMany(c => c.Samples))));

        everything.Should().NotContain("QQ123456A").And.NotContain("M000001").And.NotContain("Example Payroll");
        profile.ValuesMasked.Should().BeTrue();
    }

    [Fact]
    public void A_raw_profile_shows_values_as_they_are()
    {
        SourceProfiler.Profile(Contributions, maskValues: false).Sheets.Single().FirstRows[2].Should().StartWith(["Member Ref", "NI Number"]);
    }

    [Fact]
    public async Task A_saved_blueprint_version_is_never_replaced_by_the_same_or_a_lower_one()
    {
        var store = new InMemoryMappingBlueprintStore();
        (await store.SaveAsync(new("people", 2, null, "v2"))).Should().BeNull();

        (await store.SaveAsync(new("people", 2, null, "changed"))).Should().Contain("Version 2");
        (await store.SaveAsync(new("people", 1, null, "older"))).Should().NotBeNull();
        (await store.SaveAsync(new("people", 3, null, "v3"))).Should().BeNull();
        (await store.ReadAsync("people"))!.Yaml.Should().Be("v3");
    }
}

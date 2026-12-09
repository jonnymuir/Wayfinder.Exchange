using System.Text;
using FluentAssertions;
using Wayfinder.Exchange.Profiling;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Profiling;

/// <summary>A profile shows a file's shape, not its people: values are masked unless raw values were allowed.</summary>
public class ProfilingTests
{
    private static readonly RawBatchSnapshot Members = CsvSourceReader.Read(new MemoryStream(Encoding.UTF8.GetBytes("""
        Old Scheme Ltd: members at transfer,,,
        Extracted: March 2026,,,
        Member Ref,NI Number,Date of Birth,Salary
        M000001,QQ123456A,31/03/1961,2500.00
        M000002,QQ123457B,14/02/1972,3100.50
        M000003,,01/09/1980,"2,750.00"
        M000004,QQ123459D,22/11/1958,1800.00

        """)));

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
        var sheet = SourceProfiler.Profile(Members).Sheets.Single();

        sheet.SuggestedHeaderRow.Should().Be(3);
        sheet.RowCount.Should().Be(7);
        var nino = sheet.Columns.Single(column => column.Header == "NI Number");
        nino.Filled.Should().Be(3);
        nino.Samples.Should().OnlyContain(sample => sample.StartsWith("AA99999", StringComparison.Ordinal));
        sheet.Columns.Single(column => column.Header == "Date of Birth").Kinds.Should().ContainKey("date (99/99/9999)").WhoseValue.Should().Be(4);
        sheet.Columns.Single(column => column.Header == "Salary").Kinds
            .Should().Contain(new KeyValuePair<string, int>("decimal", 3)).And.Contain(new KeyValuePair<string, int>("text", 1));
    }

    [Fact]
    public void No_raw_value_appears_in_a_masked_profile()
    {
        var profile = SourceProfiler.Profile(Members);
        var everything = string.Join("|", profile.Sheets.SelectMany(s => s.FirstRows.SelectMany(r => r)).Concat(profile.Sheets.SelectMany(s => s.Columns.SelectMany(c => c.Samples))));

        everything.Should().NotContain("QQ123456A").And.NotContain("M000001").And.NotContain("Old Scheme");
        profile.ValuesMasked.Should().BeTrue();
    }

    [Fact]
    public void A_raw_profile_shows_values_as_they_are()
    {
        SourceProfiler.Profile(Members, maskValues: false).Sheets.Single().FirstRows[2].Should().StartWith(["Member Ref", "NI Number"]);
    }
}

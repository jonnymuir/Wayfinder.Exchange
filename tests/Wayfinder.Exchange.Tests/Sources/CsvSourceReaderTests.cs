using System.Text;
using AwesomeAssertions;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Sources;

public class CsvSourceReaderTests
{
    private static RawBatchSnapshot Read(string text, SourceLimits? limits = null) =>
        CsvSourceReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)), limits: limits);

    [Fact]
    public void Quoted_fields_keep_delimiters_doubled_quotes_and_line_breaks()
    {
        var sheet = Read("a,\"b, c\",\"say \"\"hi\"\"\",\"line\r\nbreak\"\r\n").Sheets.Single();

        sheet.Name.Should().BeNull();
        sheet.Rows.Single().Cells.Select(c => c.Value).Should().Equal("a", "b, c", "say \"hi\"", "line\r\nbreak");
    }

    [Fact]
    public void Rows_and_columns_are_numbered_as_the_source_numbers_them()
    {
        var rows = Read("h1,h2\n\n,x\n").Sheets.Single().Rows;

        rows.Select(r => r.RowNumber).Should().Equal(1, 3);
        rows[1].Cells.Single().Should().Be(new RawCell(2, "x"));
    }

    [Fact]
    public void A_tab_delimiter_reads_tsv()
    {
        var snapshot = CsvSourceReader.Read(new MemoryStream(Encoding.UTF8.GetBytes("a\tb,c\n")), '\t');

        snapshot.Sheets.Single().Rows.Single().Cells.Select(c => c.Value).Should().Equal("a", "b,c");
    }

    [Fact]
    public void A_byte_order_mark_is_not_part_of_the_first_value()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Member Ref\n")).ToArray();

        CsvSourceReader.Read(new MemoryStream(bytes)).Sheets.Single().Rows.Single().Cells.Single().Value.Should().Be("Member Ref");
    }

    [Fact]
    public void Invalid_utf8_rejects_the_file_instead_of_replacing_characters()
    {
        var act = () => CsvSourceReader.Read(new MemoryStream([0x61, 0xFF, 0x62]));

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("INVALID_ENCODING");
    }

    [Fact]
    public void An_unterminated_quote_rejects_the_file()
    {
        var act = () => Read("a,\"never closed\n");

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("UNTERMINATED_QUOTE");
    }

    [Fact]
    public void Text_after_a_closing_quote_rejects_the_file()
    {
        var act = () => Read("\"quoted\"extra,b\n");

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("TEXT_AFTER_QUOTE");
    }

    [Theory]
    [InlineData("FILE_TOO_LARGE", "a,b,c,d\n")]
    [InlineData("TOO_MANY_ROWS", "a\nb\nc\n")]
    [InlineData("TOO_MANY_COLUMNS", "a,b,c\n")]
    [InlineData("CELL_TOO_LONG", "abcdef\n")]
    public void Files_beyond_the_limits_are_refused(string code, string text)
    {
        var limits = code switch
        {
            "FILE_TOO_LARGE" => new SourceLimits { MaxFileBytes = 4 },
            "TOO_MANY_ROWS" => new SourceLimits { MaxRows = 2 },
            "TOO_MANY_COLUMNS" => new SourceLimits { MaxColumns = 2 },
            _ => new SourceLimits { MaxCellLength = 5 },
        };

        var act = () => Read(text, limits);

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be(code);
    }

    [Fact]
    public void The_snapshot_carries_the_sha256_of_the_exact_bytes()
    {
        Read("a\n").SourceFileHash.Should().Be("87428fc522803d31065e7bce3cf03fe475096631e5e07bbd7a0fde60c4cf25c7");
        Read("a\r\n").SourceFileHash.Should().NotBe(Read("a\n").SourceFileHash);
    }

    [Fact]
    public void Reading_a_row_at_a_time_gives_each_row_before_the_rest_of_the_file_is_read()
    {
        // An invalid byte a megabyte in is only found when the reading reaches it.
        var rows = string.Concat(Enumerable.Repeat("a\n", 500_000));
        var bytes = Encoding.UTF8.GetBytes("h\n" + rows).Concat(new byte[] { 0x62, 0xFF, 0x0A }).ToArray();
        using var read = CsvSourceReader.ReadRows(new MemoryStream(bytes)).GetEnumerator();

        read.MoveNext().Should().BeTrue();
        read.Current.Should().BeEquivalentTo(new RawRow(1, [new RawCell(1, "h")]));
        FluentActions.Invoking(() =>
        {
            while (read.MoveNext())
            {
            }
        }).Should().Throw<SourceReadException>().Which.Code.Should().Be("INVALID_ENCODING");
    }

    [Fact]
    public void Reading_a_row_at_a_time_gives_the_same_rows_as_reading_the_whole_file()
    {
        var text = "\uFEFFh1,h2\r\n\n\"a, \"\"b\"\"\",x\r\n,y\n\"line\nbreak\",z";
        var whole = Read(text).Sheets.Single().Rows;

        CsvSourceReader.ReadRows(new MemoryStream(Encoding.UTF8.GetBytes(text))).Should().BeEquivalentTo(whole, options => options.WithStrictOrdering());
    }
}

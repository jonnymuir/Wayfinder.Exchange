using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Sources;

public class XlsxSourceReaderTests
{
    private static RawBatchSnapshot Read(byte[] bytes, SourceLimits? limits = null) =>
        XlsxSourceReader.Read(new MemoryStream(bytes), limits);

    [Fact]
    public void Every_sheet_is_read_in_workbook_order_with_stored_values_and_coordinates()
    {
        var workbook = Workbooks.Build(
            ("Members", [["Member Ref", "Joined"], ["M000001", new TestCell { Number = "45382" }]]),
            ("Payment history", [["Member Ref"], [null, null], ["M000001"]]));

        var snapshot = Read(workbook);

        snapshot.Sheets.Select(s => s.Name).Should().Equal("Members", "Payment history");
        snapshot.FindSheet("Members")!.Rows[1].Cells.Should().Equal(new RawCell(1, "M000001"), new RawCell(2, "45382"));
        snapshot.FindSheet("Payment history")!.Rows.Select(r => r.RowNumber).Should().Equal(1, 3);
    }

    [Fact]
    public void A_row_stored_out_of_column_order_is_read_in_column_order_keeping_the_first_cell_of_each_column()
    {
        var workbook = Workbooks.Build(("Sheet1", [["a", "b", "c"]]));
        var reordered = Workbooks.Edit(workbook, sheetData =>
        {
            var row = sheetData.Elements<DocumentFormat.OpenXml.Spreadsheet.Row>().Single();
            var cells = row.Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>().ToList();
            var duplicate = (DocumentFormat.OpenXml.Spreadsheet.Cell)cells[0].CloneNode(true);
            duplicate.CellValue = new DocumentFormat.OpenXml.Spreadsheet.CellValue("1");
            duplicate.DataType = null;
            row.RemoveAllChildren();
            row.Append(cells[2], cells[0], duplicate, cells[1]);
        });

        Read(reordered).Sheets.Single().Rows.Single().Cells.Should().Equal(new RawCell(1, "a"), new RawCell(2, "b"), new RawCell(3, "c"));
    }

    [Fact]
    public void A_formula_cell_gives_its_cached_value_and_is_flagged()
    {
        var workbook = Workbooks.Build(("Sheet1", [[new TestCell { Number = "42", Formula = "6*7" }]]));

        Read(workbook).Sheets.Single().Rows.Single().Cells.Single().Should().Be(new RawCell(1, "42", IsFormula: true));
    }

    [Fact]
    public void An_error_cell_is_flagged()
    {
        var workbook = Workbooks.Build(("Sheet1", [[new TestCell { Error = "#N/A" }]]));

        Read(workbook).Sheets.Single().Rows.Single().Cells.Single().Should().Be(new RawCell(1, "#N/A", IsError: true));
    }

    [Fact]
    public void A_workbook_that_expands_beyond_the_limit_is_refused_before_it_is_opened()
    {
        var workbook = Workbooks.Build(("Sheet1", [["a"]]));

        var act = () => Read(workbook, new SourceLimits { MaxUncompressedBytes = 100 });

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("ARCHIVE_TOO_LARGE");
    }

    [Fact]
    public void An_archive_with_too_many_parts_is_refused()
    {
        var act = () => Read(Workbooks.Build(("Sheet1", [["a"]])), new SourceLimits { MaxArchiveEntries = 2 });

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("ARCHIVE_TOO_COMPLEX");
    }

    [Fact]
    public void A_file_that_is_not_a_workbook_is_refused()
    {
        var act = () => Read(Encoding.UTF8.GetBytes("Member Ref,Name\n"));

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("NOT_A_WORKBOOK");
    }

    [Fact]
    public void A_zip_that_is_not_a_workbook_is_refused()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("readme.txt").Open());
            writer.Write("not a workbook");
        }

        var act = () => Read(stream.ToArray());

        act.Should().Throw<SourceReadException>().Which.Code.Should().Be("NOT_A_WORKBOOK");
    }
}

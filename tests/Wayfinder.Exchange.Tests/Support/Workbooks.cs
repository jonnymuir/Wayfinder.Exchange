using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>A cell to write: text (stored as a shared string), a number, a formula with its cached value, or an error.</summary>
public sealed record TestCell
{
    public string? Text { get; init; }

    public string? Number { get; init; }

    public string? Formula { get; init; }

    public string? Error { get; init; }

    public static implicit operator TestCell(string text) => new() { Text = text };
}

/// <summary>Builds real .xlsx workbooks in memory with the OpenXml SDK, so tests read the same format users upload.</summary>
public static class Workbooks
{
    public static byte[] Build(params (string Name, TestCell?[][] Rows)[] sheets)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook(new Sheets());
            var strings = workbook.AddNewPart<SharedStringTablePart>();
            strings.SharedStringTable = new SharedStringTable();
            uint sheetId = 1;
            foreach (var (name, rows) in sheets)
            {
                var part = workbook.AddNewPart<WorksheetPart>();
                part.Worksheet = new Worksheet(new SheetData(rows.Select((cells, i) => BuildRow(cells, (uint)i + 1, strings.SharedStringTable))));
                workbook.Workbook.Sheets!.Append(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = sheetId++, Name = name });
            }
        }

        return stream.ToArray();
    }

    private static Row BuildRow(TestCell?[] cells, uint rowIndex, SharedStringTable strings)
    {
        var row = new Row { RowIndex = rowIndex };
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] is { } cell)
            {
                row.Append(BuildCell(cell, $"{(char)('A' + i)}{rowIndex}", strings));
            }
        }

        return row;
    }

    private static Cell BuildCell(TestCell cell, string reference, SharedStringTable strings)
    {
        var built = new Cell { CellReference = reference };
        if (cell.Text is not null)
        {
            strings.Append(new SharedStringItem(new Text(cell.Text)));
            built.DataType = CellValues.SharedString;
            built.CellValue = new CellValue((strings.ChildElements.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (cell.Error is not null)
        {
            built.DataType = CellValues.Error;
            built.CellValue = new CellValue(cell.Error);
        }
        else
        {
            built.CellValue = new CellValue(cell.Number ?? "");
        }

        if (cell.Formula is not null)
        {
            built.CellFormula = new CellFormula(cell.Formula);
        }

        return built;
    }
}

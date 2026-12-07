using System.IO.Compression;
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

/// <summary>
/// Builds real .xlsx workbooks in memory with the OpenXml SDK, so tests read the same format users
/// upload. The same sheets always give the same bytes, so a workbook's hash can be in a golden result.
/// </summary>
public static class Workbooks
{
    // The zip format stores a write time per entry, and the SDK invents relationship ids. Fixing both
    // keeps the bytes, and so the file hash, stable.
    private static readonly DateTimeOffset FixedEntryTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static byte[] Build(params (string Name, TestCell?[][] Rows)[] sheets)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddNewPart<WorkbookPart>("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml", "rIdWorkbook");
            workbook.Workbook = new Workbook(new Sheets());
            var strings = workbook.AddNewPart<SharedStringTablePart>("rIdStrings");
            strings.SharedStringTable = new SharedStringTable();
            uint sheetId = 1;
            foreach (var (name, rows) in sheets)
            {
                var part = workbook.AddNewPart<WorksheetPart>($"rIdSheet{sheetId}");
                part.Worksheet = new Worksheet(new SheetData(rows.Select((cells, i) => BuildRow(cells, (uint)i + 1, strings.SharedStringTable))));
                workbook.Workbook.Sheets!.Append(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = sheetId++, Name = name });
            }
        }

        return WithFixedEntryTimes(stream.ToArray());
    }

    /// <summary>A copy of a workbook with its first sheet's data changed, to store what the SDK would not write itself.</summary>
    public static byte[] Edit(byte[] workbook, Action<SheetData> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        using var stream = new MemoryStream();
        stream.Write(workbook);
        using (var document = SpreadsheetDocument.Open(stream, isEditable: true))
        {
            var part = document.WorkbookPart!.WorksheetParts.First();
            change(part.Worksheet!.GetFirstChild<SheetData>()!);
            part.Worksheet!.Save();
        }

        return WithFixedEntryTimes(stream.ToArray());
    }

    private static byte[] WithFixedEntryTimes(byte[] workbook)
    {
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                var copy = target.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                copy.LastWriteTime = FixedEntryTime;
                using var from = entry.Open();
                using var to = copy.Open();
                from.CopyTo(to);
            }
        }

        return output.ToArray();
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

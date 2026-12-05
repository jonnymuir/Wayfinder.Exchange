using System.Globalization;
using DocumentFormat.OpenXml.Spreadsheet;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Excel;

/// <summary>Reads one worksheet row's cells as stored, resolving shared strings and booleans.</summary>
internal static class XlsxCells
{
    public static List<RawCell> Read(Row row, List<string> sharedStrings, string sheet, int rowNumber, SourceLimits limits)
    {
        var cells = new List<RawCell>();
        var previousColumn = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            var column = ColumnOf(cell.CellReference?.Value) ?? previousColumn + 1;
            previousColumn = column;
            if (column > limits.MaxColumns)
            {
                throw new SourceReadException("TOO_MANY_COLUMNS", $"Sheet '{sheet}' row {rowNumber} has more than {limits.MaxColumns} columns.");
            }

            var value = ValueOf(cell, sharedStrings);
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (value.Length > limits.MaxCellLength)
            {
                throw new SourceReadException("CELL_TOO_LONG", $"{CellReference.Of(sheet, rowNumber, column)} is longer than {limits.MaxCellLength} characters.");
            }

            var isError = cell.DataType?.Value == CellValues.Error;
            cells.Add(new RawCell(column, value, IsFormula: cell.CellFormula is not null, IsError: isError));
        }

        return cells;
    }

    private static string? ValueOf(Cell cell, List<string> sharedStrings)
    {
        var stored = cell.CellValue?.Text;
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < sharedStrings.Count
                ? sharedStrings[index]
                : throw new SourceReadException("BROKEN_SHARED_STRING", "A cell refers to a shared string the workbook does not have.");
        }

        if (type == CellValues.InlineString)
        {
            return cell.InlineString?.Text?.Text ?? string.Concat(cell.InlineString?.Elements<Run>().Select(run => run.Text?.Text ?? "") ?? []);
        }

        if (type == CellValues.Boolean)
        {
            return stored switch { "1" => "TRUE", "0" => "FALSE", _ => stored };
        }

        return stored;
    }

    /// <summary>The 1-based column of an A1 reference such as <c>AB12</c>, or null when absent.</summary>
    private static int? ColumnOf(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return null;
        }

        var column = 0;
        foreach (var c in reference.TakeWhile(char.IsAsciiLetter))
        {
            column = (column * 26) + (char.ToUpperInvariant(c) - 'A' + 1);
        }

        return column == 0 ? null : column;
    }
}

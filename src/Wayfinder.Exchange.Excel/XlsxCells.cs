using System.Globalization;
using DocumentFormat.OpenXml.Spreadsheet;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Excel;

/// <summary>What reading any row of one sheet needs: the sheet's name, the workbook's shared strings and the limits.</summary>
internal sealed record SheetContext(string Name, IReadOnlyList<string> SharedStrings, SourceLimits Limits);

/// <summary>
/// Reads one worksheet row's cells as stored, resolving shared strings and booleans. The cells come back
/// in column order, as a row's cells always are; a writer that stored them out of order, or a column twice,
/// gives the first cell stored for each column.
/// </summary>
internal static class XlsxCells
{
    public static List<RawCell> Read(Row row, int rowNumber, SheetContext context)
    {
        var limits = context.Limits;
        var cells = new List<RawCell>();
        var previousColumn = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            var column = ColumnOf(cell.CellReference?.Value) ?? previousColumn + 1;
            previousColumn = column;
            if (column > limits.MaxColumns)
            {
                throw new SourceReadException("TOO_MANY_COLUMNS", $"Sheet '{context.Name}' row {rowNumber} has more than {limits.MaxColumns} columns.");
            }

            var value = ValueOf(cell, context.SharedStrings);
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (value.Length > limits.MaxCellLength)
            {
                throw new SourceReadException("CELL_TOO_LONG", $"{CellReference.Of(context.Name, rowNumber, column)} is longer than {limits.MaxCellLength} characters.");
            }

            var isError = cell.DataType?.Value == CellValues.Error;
            cells.Add(new RawCell(column, value, IsFormula: cell.CellFormula is not null, IsError: isError));
        }

        return InColumnOrder(cells) ? cells : [.. cells.DistinctBy(cell => cell.Column).OrderBy(cell => cell.Column)];
    }

    private static bool InColumnOrder(List<RawCell> cells) => cells.Zip(cells.Skip(1)).All(pair => pair.Second.Column > pair.First.Column);

    private static string? ValueOf(Cell cell, IReadOnlyList<string> sharedStrings)
    {
        var stored = cell.CellValue?.Text;
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return SharedString(stored, sharedStrings);
        }

        if (type == CellValues.InlineString)
        {
            return InlineText(cell.InlineString);
        }

        return type == CellValues.Boolean ? BooleanText(stored) : stored;
    }

    private static string SharedString(string? index, IReadOnlyList<string> sharedStrings) =>
        int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var position) && position < sharedStrings.Count
            ? sharedStrings[position]
            : throw new SourceReadException("BROKEN_SHARED_STRING", "A cell refers to a shared string the workbook does not have.");

    /// <summary>An inline string's plain text, or its rich-text runs joined.</summary>
    private static string InlineText(InlineString? inline)
    {
        if (inline?.Text?.Text is { } text)
        {
            return text;
        }

        return string.Concat(inline?.Elements<Run>().Select(run => run.Text?.Text ?? "") ?? []);
    }

    private static string? BooleanText(string? stored) => stored switch
    {
        "1" => "TRUE",
        "0" => "FALSE",
        _ => stored,
    };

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

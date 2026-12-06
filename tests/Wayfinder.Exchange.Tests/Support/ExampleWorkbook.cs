using System.Text.RegularExpressions;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>
/// Builds a worked example's workbook from one CSV per sheet (<c>Members.csv</c> becomes the sheet
/// <c>Members</c>), so the example stays readable text in the repo. A value written only with digits
/// is stored as a number cell, the way a spreadsheet app stores it; anything else is text.
/// </summary>
public static partial class ExampleWorkbook
{
    public static byte[] Build(string directory, params string[] sheetNames) =>
        Workbooks.Build([.. sheetNames.Select(name => (name, ReadSheet(Path.Combine(directory, $"{name}.csv"))))]);

    private static TestCell?[][] ReadSheet(string path)
    {
        using var stream = File.OpenRead(path);
        var rows = CsvSourceReader.Read(stream).Sheets.Single().Rows;
        var height = rows.Max(row => row.RowNumber);
        return [.. Enumerable.Range(1, height).Select(number => ToCells(rows.FirstOrDefault(row => row.RowNumber == number)))];
    }

    private static TestCell?[] ToCells(RawRow? row)
    {
        if (row is null)
        {
            return [];
        }

        var cells = new TestCell?[row.Cells.Max(cell => cell.Column)];
        foreach (var cell in row.Cells)
        {
            cells[cell.Column - 1] = Number().IsMatch(cell.Value) ? new TestCell { Number = cell.Value } : cell.Value;
        }

        return cells;
    }

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}

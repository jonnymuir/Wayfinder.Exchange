using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Where a record set's columns are in its sheet, found by matching the source profile's headers
/// against the declared header row. This is the source fingerprint: a sheet that is missing, or
/// lacks a declared header, rejects the batch before any row is read. Only the rows up to the header
/// are read to find it; the data rows are read when they are enumerated.
/// </summary>
internal sealed class RecordSetLayout
{
    private readonly Dictionary<string, int> _columns;
    private readonly Func<IEnumerable<RawRow>> _rows;
    private readonly int _headerRow;

    private RecordSetLayout(string? sheetName, Dictionary<string, int> columns, Func<IEnumerable<RawRow>> rows, int headerRow)
    {
        SheetName = sheetName;
        _columns = columns;
        _rows = rows;
        _headerRow = headerRow;
    }

    public string? SheetName { get; }

    /// <summary>The rows up to and including the header, as the sheet has them.</summary>
    public IEnumerable<RawRow> Header() => _rows().TakeWhile(row => row.RowNumber <= _headerRow);

    /// <summary>The rows after the header with any value in them, in source order, read as they are enumerated.</summary>
    public IEnumerable<RawRow> DataRows() =>
        _rows().Where(row => row.RowNumber > _headerRow && row.Cells.Any(c => !string.IsNullOrWhiteSpace(c.Value)));

    public int ColumnIndex(string columnKey) => _columns[columnKey];

    /// <summary>The row's cell in a column, found by binary search: a row's cells are in column order.</summary>
    public RawCell? CellFor(RawRow row, string columnKey)
    {
        var index = _columns[columnKey];
        var cells = row.Cells;
        var (low, high) = (0, cells.Count - 1);
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var column = cells[middle].Column;
            if (column == index)
            {
                return cells[middle];
            }

            (low, high) = column < index ? (middle + 1, high) : (low, middle - 1);
        }

        return null;
    }

    /// <summary>A row with some cells replaced by column index: each given column gets the value, or loses its cell when the value is blank.</summary>
    public static RawRow Corrected(RawRow row, IReadOnlyDictionary<int, string?> cells)
    {
        var kept = row.Cells.Where(cell => !cells.ContainsKey(cell.Column));
        var added = cells.Where(pair => !string.IsNullOrEmpty(pair.Value)).Select(pair => new RawCell(pair.Key, pair.Value!));
        return row with { Cells = [.. kept.Concat(added).OrderBy(cell => cell.Column)] };
    }

    public static RecordSetLayout? Build(RecordSetDefinition recordSet, ISourceSheets sheets, List<SimulationIssue> batchIssues)
    {
        var sheetName = recordSet.Source.Sheet;
        var sheet = sheets.Sheet(sheetName);
        if (sheet is null)
        {
            batchIssues.Add(Error("SHEET_MISSING", $"{recordSet.Key}: the source has no sheet called '{sheetName}'."));
            return null;
        }

        var headerRowNumber = recordSet.Source.HeaderRow;
        var headerRow = sheet().TakeWhile(row => row.RowNumber <= headerRowNumber).FirstOrDefault(row => row.RowNumber == headerRowNumber);
        var headers = (headerRow?.Cells ?? [])
            .GroupBy(cell => cell.Value.Trim(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(cell => cell.Column).ToList(), StringComparer.Ordinal);

        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var column in recordSet.Columns)
        {
            var header = column.Header.Trim();
            if (!headers.TryGetValue(header, out var positions))
            {
                batchIssues.Add(Error("HEADER_NOT_FOUND", $"{recordSet.Key}: row {Row(headerRowNumber)} has no '{header}' header.", sheetName, headerRowNumber));
            }
            else if (positions.Count > 1)
            {
                batchIssues.Add(Error("HEADER_REPEATED", $"{recordSet.Key}: row {Row(headerRowNumber)} has '{header}' more than once.", sheetName, headerRowNumber));
            }
            else
            {
                columns[column.Key] = positions[0];
            }
        }

        if (columns.Count < recordSet.Columns.Count)
        {
            return null;
        }

        return new RecordSetLayout(sheetName, columns, sheet, headerRowNumber);
    }

    private static string Row(int row) => row.ToString(CultureInfo.InvariantCulture);

    private static SimulationIssue Error(string code, string message, string? sheet = null, int? row = null) =>
        new(code, IssueSeverity.Error, message, Cell: row is null ? null : CellReference.OfRow(sheet, row.Value));
}

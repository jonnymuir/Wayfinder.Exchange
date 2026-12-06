using System.Globalization;
using System.Text.RegularExpressions;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Profiling;

/// <summary>What a source file looks like, for writing a mapping blueprint against it.</summary>
public sealed record SourceProfile(string SourceFileHash, IReadOnlyList<SheetProfile> Sheets, bool ValuesMasked);

/// <summary>
/// One sheet: its first rows as they appear (masked unless raw values were allowed), the row most likely
/// to hold the headers, and each column's profile below that row.
/// </summary>
public sealed record SheetProfile(
    string? Name,
    int RowCount,
    IReadOnlyList<IReadOnlyList<string>> FirstRows,
    int SuggestedHeaderRow,
    IReadOnlyList<ColumnProfile> Columns);

/// <summary>
/// One column under the suggested header row: how many cells hold a value, how many of those read as
/// each kind, how many distinct values there are (up to a cap), the longest value, and a few samples.
/// </summary>
public sealed record ColumnProfile(
    string Column,
    string Header,
    int Filled,
    IReadOnlyDictionary<string, int> Kinds,
    int Distinct,
    int MaxLength,
    IReadOnlyList<string> Samples);

/// <summary>
/// Profiles a snapshot without a blueprint. It guesses nothing it cannot back with counts: the suggested
/// header row is the first row whose cells are all text and that has rows under it, and each value is
/// counted under every kind it reads as, so an author sees exactly how mixed a column is.
/// </summary>
public static partial class SourceProfiler
{
    private const int FirstRowCount = 8;
    private const int SampleCount = 5;
    private const int DistinctCap = 1000;

    public static SourceProfile Profile(RawBatchSnapshot snapshot, bool maskValues = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string Show(string value) => maskValues ? ValueMask.Mask(value) : value;
        return new SourceProfile(snapshot.SourceFileHash, [.. snapshot.Sheets.Select(sheet => ProfileSheet(sheet, Show))], maskValues);
    }

    private static SheetProfile ProfileSheet(RawSheet sheet, Func<string, string> show)
    {
        var headerRow = SuggestHeaderRow(sheet);
        var header = sheet.Rows.FirstOrDefault(row => row.RowNumber == headerRow);
        var below = sheet.Rows.Where(row => row.RowNumber > headerRow).ToList();
        var columns = sheet.Rows.SelectMany(row => row.Cells).Select(cell => cell.Column).Distinct().Order();
        return new SheetProfile(
            sheet.Name,
            sheet.Rows.Count,
            [.. sheet.Rows.Take(FirstRowCount).Select(row => (IReadOnlyList<string>)[.. Cells(row, show)])],
            headerRow,
            [.. columns.Select(column => ProfileColumn(column, header, below, show))]);
    }

    private static IEnumerable<string> Cells(RawRow row, Func<string, string> show)
    {
        var width = row.Cells.Count == 0 ? 0 : row.Cells.Max(cell => cell.Column);
        return Enumerable.Range(1, width).Select(column => row.Cells.FirstOrDefault(cell => cell.Column == column) is { } cell ? show(cell.Value) : "");
    }

    /// <summary>The first row whose cells are all text (none reads as a number or a date) and that has a row under it.</summary>
    private static int SuggestHeaderRow(RawSheet sheet)
    {
        var lastRow = sheet.Rows.Count == 0 ? 0 : sheet.Rows[^1].RowNumber;
        var header = sheet.Rows.FirstOrDefault(row =>
            row.RowNumber < lastRow && row.Cells.Count > 1 && row.Cells.All(cell => KindsOf(cell.Value).SequenceEqual(["text"])));
        return header?.RowNumber ?? 1;
    }

    private static ColumnProfile ProfileColumn(int column, RawRow? header, List<RawRow> rows, Func<string, string> show)
    {
        var values = rows.Select(row => row.Cells.FirstOrDefault(cell => cell.Column == column)?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!).ToList();
        var kinds = values.SelectMany(KindsOf).GroupBy(kind => kind, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        return new ColumnProfile(
            CellReference.ColumnLetters(column),
            header?.Cells.FirstOrDefault(cell => cell.Column == column)?.Value ?? "",
            values.Count,
            kinds,
            values.Distinct(StringComparer.Ordinal).Take(DistinctCap).Count(),
            values.Count == 0 ? 0 : values.Max(value => value.Length),
            [.. values.Distinct(StringComparer.Ordinal).Take(SampleCount).Select(show)]);
    }

    /// <summary>Every kind a value reads as: integer, decimal, boolean, a date pattern, or otherwise text.</summary>
    private static IEnumerable<string> KindsOf(string value)
    {
        var trimmed = value.Trim();
        var kinds = new List<string>();
        if (Integer().IsMatch(trimmed)) kinds.Add("integer");
        if (Decimal().IsMatch(trimmed)) kinds.Add("decimal");
        if (bool.TryParse(trimmed, out _)) kinds.Add("boolean");
        if (SlashDate().IsMatch(trimmed)) kinds.Add("date (99/99/9999)");
        if (IsoDate().IsMatch(trimmed)) kinds.Add("date (yyyy-MM-dd)");
        if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var serial) && serial is >= 61 and <= 2958465)
        {
            kinds.Add("possible excel serial date");
        }

        return kinds.Count == 0 ? ["text"] : kinds;
    }

    [GeneratedRegex(@"^-?[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Integer();

    [GeneratedRegex(@"^-?[0-9]+\.[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Decimal();

    [GeneratedRegex(@"^[0-9]{1,2}/[0-9]{1,2}/[0-9]{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlashDate();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDate();
}

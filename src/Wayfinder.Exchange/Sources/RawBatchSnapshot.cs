using System.Globalization;
using System.Security.Cryptography;

namespace Wayfinder.Exchange.Sources;

/// <summary>
/// A source file exactly as read: every non-empty cell with its coordinates and stored text, and
/// the file's SHA-256. Immutable; typing and mapping happen later, against a blueprint.
/// </summary>
public sealed record RawBatchSnapshot(string SourceFileHash, IReadOnlyList<RawSheet> Sheets)
{
    public static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The sheet with this name, or for a source with one unnamed sheet (CSV), that sheet when <paramref name="name"/> is null.</summary>
    public RawSheet? FindSheet(string? name) =>
        Sheets.FirstOrDefault(sheet => string.Equals(sheet.Name, name, StringComparison.Ordinal));
}

/// <summary>One sheet. <see cref="Name"/> is null for a CSV file. Rows are in source order and may skip numbers where the source has empty rows.</summary>
public sealed record RawSheet(string? Name, IReadOnlyList<RawRow> Rows);

/// <summary>One row, numbered from 1 as the source numbers it. Cells are in column order and omit empty cells.</summary>
public sealed record RawRow(int RowNumber, IReadOnlyList<RawCell> Cells);

/// <summary>
/// One cell. <see cref="Column"/> is 1-based. <see cref="Value"/> is the stored text, unchanged:
/// for a workbook number that is its invariant stored form, for a date its serial day number.
/// <see cref="IsFormula"/> marks a workbook cell whose value is a formula's cached result, and
/// <see cref="IsError"/> one holding an error such as <c>#N/A</c>.
/// </summary>
public sealed record RawCell(int Column, string Value, bool IsFormula = false, bool IsError = false);

public static class CellReference
{
    /// <summary>An A1-style reference, prefixed with the sheet name when there is one: <c>Members!C12</c>.</summary>
    public static string Of(string? sheet, int row, int column) =>
        $"{SheetPrefix(sheet)}{ColumnLetters(column)}{row.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>A whole-row reference, used as a row's stable key: <c>Members!R12</c>.</summary>
    public static string OfRow(string? sheet, int row) =>
        $"{SheetPrefix(sheet)}R{row.ToString(CultureInfo.InvariantCulture)}";

    public static string ColumnLetters(int column)
    {
        var letters = "";
        for (var n = column; n > 0; n = (n - 1) / 26)
        {
            letters = (char)('A' + ((n - 1) % 26)) + letters;
        }

        return letters;
    }

    private static string SheetPrefix(string? sheet) => sheet is null ? "" : $"{sheet}!";
}

/// <summary>Bounds on what a reader accepts, so a hostile or broken file cannot force unbounded work.</summary>
public sealed record SourceLimits
{
    public static readonly SourceLimits Default = new();

    public long MaxFileBytes { get; init; } = 100L * 1024 * 1024;

    public int MaxRows { get; init; } = 1_000_000;

    public int MaxColumns { get; init; } = 1_000;

    public int MaxCellLength { get; init; } = 32_767;

    /// <summary>For zip-based formats (.xlsx): the most the archive may expand to.</summary>
    public long MaxUncompressedBytes { get; init; } = 1024L * 1024 * 1024;

    public int MaxArchiveEntries { get; init; } = 10_000;
}

/// <summary>The file could not be read at all. <see cref="Code"/> is a stable reason code.</summary>
public sealed class SourceReadException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

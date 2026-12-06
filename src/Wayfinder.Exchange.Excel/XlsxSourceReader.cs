using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Excel;

/// <summary>
/// Reads an .xlsx workbook into a snapshot: every sheet in workbook order, every non-empty cell
/// with its stored value. Formulas are never evaluated (a formula cell gives its cached result and
/// is flagged), external links are never followed, and the archive is checked against the limits
/// before it is opened, because an .xlsx is a zip and a small one can expand enormously.
/// </summary>
public static class XlsxSourceReader
{
    public static RawBatchSnapshot Read(Stream stream, SourceLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        limits ??= SourceLimits.Default;
        var bytes = SourceBytes.ReadAll(stream, limits);
        CheckArchive(bytes, limits);

        try
        {
            using var document = SpreadsheetDocument.Open(new MemoryStream(bytes, writable: false), isEditable: false, new OpenSettings
            {
                MaxCharactersInPart = limits.MaxUncompressedBytes,
            });
            var workbook = document.WorkbookPart ?? throw new SourceReadException("NOT_A_WORKBOOK", "The file has no workbook.");
            var sharedStrings = ReadSharedStrings(workbook);
            var sheets = (workbook.Workbook?.Sheets?.Elements<Sheet>() ?? [])
                .Select(sheet => ReadSheet(workbook, sheet, sharedStrings, limits))
                .ToList();
            return new RawBatchSnapshot(RawBatchSnapshot.HashOf(bytes), sheets);
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException)
        {
            throw new SourceReadException("NOT_A_WORKBOOK", "The file is not a readable .xlsx workbook.");
        }
    }

    private static void CheckArchive(byte[] bytes, SourceLimits limits)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > limits.MaxArchiveEntries)
            {
                throw new SourceReadException("ARCHIVE_TOO_COMPLEX", $"The workbook has more than {limits.MaxArchiveEntries} parts.");
            }

            if (archive.Entries.Sum(entry => entry.Length) > limits.MaxUncompressedBytes)
            {
                throw new SourceReadException("ARCHIVE_TOO_LARGE", $"The workbook expands to more than {limits.MaxUncompressedBytes} bytes.");
            }
        }
        catch (InvalidDataException)
        {
            throw new SourceReadException("NOT_A_WORKBOOK", "The file is not a readable .xlsx workbook.");
        }
    }

    private static List<string> ReadSharedStrings(WorkbookPart workbook)
    {
        var strings = new List<string>();
        var part = workbook.SharedStringTablePart;
        if (part is null)
        {
            return strings;
        }

        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
            {
                strings.Add(TextOf((SharedStringItem)reader.LoadCurrentElement()!));
            }
        }

        return strings;
    }

    /// <summary>The visible text of a string item: its plain text or rich-text runs, without phonetic hints.</summary>
    private static string TextOf(OpenXmlElement item) =>
        item.Elements<Text>().Any()
            ? string.Concat(item.Elements<Text>().Select(t => t.Text))
            : string.Concat(item.Elements<Run>().Select(run => run.Text?.Text ?? ""));

    private static RawSheet ReadSheet(WorkbookPart workbook, Sheet sheet, List<string> sharedStrings, SourceLimits limits)
    {
        var context = new SheetContext(sheet.Name?.Value ?? "", sharedStrings, limits);
        var rows = new List<RawRow>();
        var previousRow = 0;
        foreach (var row in RowsOf(workbook, sheet))
        {
            previousRow = (int?)row.RowIndex?.Value ?? previousRow + 1;
            var cells = XlsxCells.Read(row, previousRow, context);
            if (cells.Count == 0)
            {
                continue;
            }

            if (rows.Count >= limits.MaxRows)
            {
                throw new SourceReadException("TOO_MANY_ROWS", $"Sheet '{context.Name}' has more than {limits.MaxRows} rows.");
            }

            rows.Add(new RawRow(previousRow, cells));
        }

        return new RawSheet(context.Name, rows);
    }

    /// <summary>Streams a sheet's rows one at a time, so a large sheet is never loaded whole. A sheet with no part has no rows.</summary>
    private static IEnumerable<Row> RowsOf(WorkbookPart workbook, Sheet sheet)
    {
        if (sheet.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part)
        {
            yield break;
        }

        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(Row) && reader.IsStartElement)
            {
                yield return (Row)reader.LoadCurrentElement()!;
            }
        }
    }
}

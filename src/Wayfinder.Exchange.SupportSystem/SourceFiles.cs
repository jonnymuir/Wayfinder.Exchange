using Wayfinder.Engine.Abstractions;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Sources;
using Wayfinder.Models.ServiceDesign;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>Reads an uploaded file from the host's file storage into a snapshot, choosing the reader by its name.</summary>
internal static class SourceFiles
{
    public static async Task<RawBatchSnapshot> ReadAsync(IServiceRequestFileStorage files, ServiceRequestFileReference file, CancellationToken ct)
    {
        await using var stream = await files.OpenReadAsync(file.StorageKey, ct)
            ?? throw new SourceReadException("FILE_MISSING", "The uploaded file could not be found.");
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        return Path.GetExtension(file.OriginalFileName).ToUpperInvariant() switch
        {
            ".CSV" => CsvSourceReader.Read(buffer),
            ".TSV" => CsvSourceReader.Read(buffer, '\t'),
            ".XLSX" => XlsxSourceReader.Read(buffer),
            _ => throw new SourceReadException("UNSUPPORTED_FILE_TYPE", "Upload a .csv, .tsv or .xlsx file."),
        };
    }
}

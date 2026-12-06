using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Mcp;

/// <summary>Reads a sample file an agent sends as base64, choosing the reader by its name.</summary>
internal static class SampleFiles
{
    public static RawBatchSnapshot Read(string fileName, string contentBase64, ExchangeMcpOptions options)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(contentBase64);
        }
        catch (FormatException)
        {
            throw new SourceReadException("NOT_BASE64", "contentBase64 is not valid base64.");
        }

        if (bytes.Length > options.MaxFileBytes)
        {
            throw new SourceReadException("FILE_TOO_LARGE", $"The sample is larger than {options.MaxFileBytes} bytes; send a smaller sample.");
        }

        using var stream = new MemoryStream(bytes, writable: false);
        return Path.GetExtension(fileName).ToUpperInvariant() switch
        {
            ".CSV" => CsvSourceReader.Read(stream),
            ".TSV" => CsvSourceReader.Read(stream, '\t'),
            ".XLSX" => XlsxSourceReader.Read(stream),
            _ => throw new SourceReadException("UNSUPPORTED_FILE_TYPE", "Send a .csv, .tsv or .xlsx file."),
        };
    }

    /// <summary>Whether to show raw values: only when the agent asked and the host allows it.</summary>
    public static bool ShowRaw(bool requested, ExchangeMcpOptions options) => requested && options.AllowRawValues;
}

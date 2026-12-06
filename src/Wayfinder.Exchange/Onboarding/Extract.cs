using System.Security.Cryptography;
using System.Text;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>One file of an extract, read, under the source name the package gives it.</summary>
public sealed record ExtractFile(string Name, RawBatchSnapshot Snapshot);

/// <summary>
/// An extract of several files as one snapshot: each file's single sheet is named after its source, so
/// a record set reads a file the way it reads a workbook's sheet, and a cell reads <c>members!C12</c>.
/// The snapshot's hash covers every file's name and hash.
/// </summary>
public static class Extract
{
    public static RawBatchSnapshot Combine(IReadOnlyList<ExtractFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var ordered = files.OrderBy(file => file.Name, StringComparer.Ordinal).ToList();
        var sheets = new List<RawSheet>();
        foreach (var file in ordered)
        {
            if (file.Snapshot.Sheets.Count != 1)
            {
                throw new SourceReadException("EXTRACT_FILE_NOT_FLAT", $"'{file.Name}' has {file.Snapshot.Sheets.Count} sheets; an extract file is one flat table.");
            }

            sheets.Add(file.Snapshot.Sheets[0] with { Name = file.Name });
        }

        var manifest = string.Concat(ordered.Select(file => $"{file.Name}\t{file.Snapshot.SourceFileHash}\n"));
        return new RawBatchSnapshot(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest))), sheets);
    }
}

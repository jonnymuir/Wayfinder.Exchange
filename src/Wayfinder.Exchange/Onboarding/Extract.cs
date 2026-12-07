using System.Security.Cryptography;
using System.Text;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// One file of an extract, under the source name the package gives it: its SHA-256 and its rows. A file
/// read from disk is read again, a row at a time, each time its rows are enumerated, so it is never held
/// whole; reading it to the end checks it still has the hash it was named by.
/// </summary>
public sealed class ExtractFile
{
    private readonly Func<IEnumerable<RawRow>> _rows;

    /// <summary>A file already read whole, as a snapshot with one sheet.</summary>
    public ExtractFile(string name, RawBatchSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Sheets.Count != 1)
        {
            throw new SourceReadException("EXTRACT_FILE_NOT_FLAT", $"'{name}' has {snapshot.Sheets.Count} sheets; an extract file is one flat table.");
        }

        var rows = snapshot.Sheets[0].Rows;
        (Name, Hash, _rows) = (name, snapshot.SourceFileHash, () => rows);
    }

    private ExtractFile(string name, string hash, Func<IEnumerable<RawRow>> rows) => (Name, Hash, _rows) = (name, hash, rows);

    public string Name { get; }

    /// <summary>The SHA-256 of the file's exact bytes.</summary>
    public string Hash { get; }

    /// <summary>The file's size in bytes, when it was read from disk.</summary>
    public long? Length { get; private init; }

    /// <summary>The file's rows in source order, read as they are enumerated.</summary>
    public IEnumerable<RawRow> Rows() => _rows();

    /// <summary>The file's first rows only, in memory, read without reading the rest.</summary>
    public ExtractFile Head(int rows) => new(Name, new RawBatchSnapshot(Hash, [new RawSheet(null, [.. Rows().Take(rows)])]));

    /// <summary>The whole file in memory, as a snapshot with one unnamed sheet.</summary>
    public RawBatchSnapshot Snapshot => new(Hash, [new RawSheet(null, [.. Rows()])]);

    /// <summary>A delimited text file on disk. Its hash is taken now; its rows are read when they are enumerated.</summary>
    /// <exception cref="SourceReadException">When the rows are read: the file is not valid, is beyond <paramref name="limits"/>, or has changed.</exception>
    public static ExtractFile Read(string name, FileInfo file, char delimiter, SourceLimits limits)
    {
        ArgumentNullException.ThrowIfNull(file);
        string hash;
        using (var stream = file.OpenRead())
        {
            hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        return new ExtractFile(name, hash, () => RowsOf(file, hash, delimiter, limits)) { Length = file.Length };
    }

    private static IEnumerable<RawRow> RowsOf(FileInfo file, string hash, char delimiter, SourceLimits limits)
    {
        using var sha = SHA256.Create();
        using var stream = new CryptoStream(file.OpenRead(), sha, CryptoStreamMode.Read);
        foreach (var row in CsvSourceReader.ReadRows(stream, delimiter, limits))
        {
            yield return row;
        }

        if (Convert.ToHexStringLower(sha.Hash!) != hash)
        {
            throw new SourceReadException("EXTRACT_CHANGED", $"'{file.Name}' changed while the onboarding was running.");
        }
    }
}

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
        return new RawBatchSnapshot(Hash(ordered), [.. ordered.Select(file => new RawSheet(file.Name, [.. file.Rows()]))]);
    }

    /// <summary>The extract's hash: of each file's name and hash, in name order.</summary>
    public static string Hash(IEnumerable<ExtractFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var manifest = string.Concat(files.OrderBy(file => file.Name, StringComparer.Ordinal).Select(file => $"{file.Name}\t{file.Hash}\n"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest)));
    }
}

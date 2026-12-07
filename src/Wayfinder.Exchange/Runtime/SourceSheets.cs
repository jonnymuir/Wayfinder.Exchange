using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Runtime;

/// <summary>The sheets a run reads, by name: each sheet's rows are read again each time they are enumerated.</summary>
internal interface ISourceSheets
{
    /// <summary>The hash naming every sheet's bytes.</summary>
    string Hash { get; }

    /// <summary>The sheet's rows in source order, or null when there is no such sheet.</summary>
    Func<IEnumerable<RawRow>>? Sheet(string? name);
}

/// <summary>The sheets of a file already read whole.</summary>
internal sealed class SnapshotSheets(RawBatchSnapshot snapshot) : ISourceSheets
{
    public string Hash => snapshot.SourceFileHash;

    public Func<IEnumerable<RawRow>>? Sheet(string? name) => snapshot.FindSheet(name) is { } sheet ? () => sheet.Rows : null;
}

/// <summary>An onboarding's extract: one sheet per file, named for its source, read from disk a row at a time.</summary>
internal sealed class ExtractSheets(IReadOnlyList<ExtractFile> files) : ISourceSheets
{
    private readonly Dictionary<string, ExtractFile> _files = files.ToDictionary(file => file.Name, StringComparer.Ordinal);

    public string Hash { get; } = Extract.Hash(files);

    public Func<IEnumerable<RawRow>>? Sheet(string? name) => name is not null && _files.TryGetValue(name, out var file) ? file.Rows : null;
}

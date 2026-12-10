using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Profiling;

/// <summary>An onboarding's extract profiled file by file, with how its files appear to join, and whether values are masked.</summary>
public sealed record ExtractProfile(IReadOnlyList<ExtractFileProfile> Files, IReadOnlyList<JoinSuggestion> Joins, bool ValuesMasked);

/// <summary>One extract file's profile; for a large file, how many of its first rows it was profiled from.</summary>
public sealed record ExtractFileProfile(string Name, SheetProfile Profile, int? FirstRowsOnly);

/// <summary>Profiles an onboarding's extract file by file, and suggests how its files join. A large file is profiled from its first rows.</summary>
public static class ExtractProfiles
{
    /// <summary>A file over this size is profiled from its first rows.</summary>
    private const int ProfiledRows = 100_000;

    public static ExtractProfile Of(string path, string? extractFolder, bool mask) => Of(Workspace.LoadExtract(path, extractFolder), mask);

    /// <summary>
    /// Every <c>.csv</c> and <c>.tsv</c> file in an extract folder and its folders, each named by its path from the
    /// folder, as an onboarding's <c>files</c> names it: for profiling an extract before any onboarding exists.
    /// </summary>
    public static ExtractProfile OfFolder(DirectoryInfo folder, bool mask)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var files = folder.EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => f.Extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.FullName, StringComparer.Ordinal)
            .Select(f => WorkspaceFolder.Read(Path.GetRelativePath(folder.FullName, f.FullName).Replace('\\', '/'), f))
            .ToList();
        return Of(files, mask);
    }

    private static ExtractProfile Of(IReadOnlyList<ExtractFile> extract, bool mask)
    {
        var read = extract.Select(f => (Large: f.Length > ExtractSample.LargeBytes, File: f)).ToList();
        var files = read.Select(f => f.Large ? f.File.Head(ProfiledRows) : f.File).ToList();
        return new ExtractProfile(
            [.. files.Zip(read, (f, r) => new ExtractFileProfile(f.Name, SourceProfiler.Profile(f.Snapshot, mask).Sheets[0], r.Large ? ProfiledRows : null))],
            JoinSuggestions.Find(files),
            mask);
    }
}

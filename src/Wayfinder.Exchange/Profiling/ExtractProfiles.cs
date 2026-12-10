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

    public static ExtractProfile Of(string path, string? extractFolder, bool mask)
    {
        var read = Workspace.LoadExtract(path, extractFolder).Select(f => (Large: f.Length > ExtractSample.LargeBytes, File: f)).ToList();
        var files = read.Select(f => f.Large ? f.File.Head(ProfiledRows) : f.File).ToList();
        return new ExtractProfile(
            [.. files.Zip(read, (f, r) => new ExtractFileProfile(f.Name, SourceProfiler.Profile(f.Snapshot, mask).Sheets[0], r.Large ? ProfiledRows : null))],
            JoinSuggestions.Find(files),
            mask);
    }
}

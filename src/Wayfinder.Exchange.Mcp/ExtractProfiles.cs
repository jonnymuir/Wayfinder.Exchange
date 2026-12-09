using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Profiling;

namespace Wayfinder.Exchange.Mcp;

/// <summary>Profiles an onboarding's extract file by file, and suggests how its files join. A large file is profiled from its first rows.</summary>
internal static class ExtractProfiles
{
    /// <summary>A file over this size is profiled from its first rows.</summary>
    private const int ProfiledRows = 100_000;

    public static object Of(string path, string? extractFolder, bool mask)
    {
        var read = Workspace.LoadExtract(path, extractFolder).Select(f => (Large: f.Length > ExtractSample.LargeBytes, File: f)).ToList();
        var files = read.Select(f => f.Large ? f.File.Head(ProfiledRows) : f.File).ToList();
        return new
        {
            Files = files.Zip(read, (f, r) => new { f.Name, Profile = SourceProfiler.Profile(f.Snapshot, mask).Sheets[0], FirstRowsOnly = r.Large ? ProfiledRows : (int?)null }),
            Joins = JoinSuggestions.Find(files),
            ValuesMasked = mask,
        };
    }
}

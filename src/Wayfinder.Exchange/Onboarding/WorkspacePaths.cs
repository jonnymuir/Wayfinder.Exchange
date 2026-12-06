using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>Paths inside a workspace: anything that leads outside its folder is refused.</summary>
public static class WorkspacePaths
{
    /// <summary>A path relative to the workspace's folder, as a full path.</summary>
    public static string Inside(DirectoryInfo root, string relative)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Check(root, Path.Combine(root.FullName, relative), relative);
    }

    internal static string Check(DirectoryInfo root, string candidate, string shown)
    {
        var full = Path.GetFullPath(candidate);
        var folder = Path.TrimEndingDirectorySeparator(root.FullName) + Path.DirectorySeparatorChar;
        return full.StartsWith(folder, StringComparison.Ordinal)
            ? full
            : throw new SourceReadException("WORKSPACE_PATH_OUTSIDE", $"'{shown}' is outside the workspace.");
    }
}

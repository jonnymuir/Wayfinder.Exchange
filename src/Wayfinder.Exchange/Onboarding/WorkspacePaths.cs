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

    internal static string Check(DirectoryInfo root, string candidate, string shown) =>
        IsInside(root, candidate) is { } full ? full : throw new SourceReadException("WORKSPACE_PATH_OUTSIDE", $"'{shown}' is outside the workspace.");

    /// <summary>An extract file's path, relative to the extract folder, which it must stay inside.</summary>
    internal static string InsideExtract(DirectoryInfo extract, string relative) =>
        IsInside(extract, Path.Combine(extract.FullName, relative)) is { } full
            ? full
            : throw new SourceReadException("EXTRACT_PATH_OUTSIDE", $"'{relative}' is outside the extract folder.");

    /// <summary>The candidate as a full path when it is inside the folder, or null.</summary>
    private static string? IsInside(DirectoryInfo root, string candidate)
    {
        var full = Path.GetFullPath(candidate);
        var folder = Path.TrimEndingDirectorySeparator(root.FullName) + Path.DirectorySeparatorChar;
        return full.StartsWith(folder, StringComparison.Ordinal) ? full : null;
    }
}

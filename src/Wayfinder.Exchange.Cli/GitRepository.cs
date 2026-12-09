using System.ComponentModel;
using System.Diagnostics;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Cli;

/// <summary>What git says about a workspace's repository. Without git, or outside a repository, it says nothing.</summary>
internal static class GitRepository
{
    /// <summary>The files a repository holds or would hold under a folder, relative to it, ignored ones aside; null outside a repository.</summary>
    public static IEnumerable<string>? Files(string folder) =>
        IsRepository(folder)
            ? Git(folder, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", ".")!.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(f => File.Exists(Path.Combine(folder, f)))
            : null;

    /// <summary>
    /// The commit the files were read from, and whether each is exactly as committed; null when they are not all
    /// committed files of one repository.
    /// </summary>
    public static WorkspaceCommit? Commit(IReadOnlyList<string> paths)
    {
        var folder = paths.Count == 0 ? null : Path.GetDirectoryName(paths[0]);
        if (folder is null || !IsRepository(folder))
        {
            return null;
        }

        string[] files = ["--", .. paths.Select(path => Path.GetRelativePath(folder, path))];
        var committed = Git(folder, ["ls-files", "--error-unmatch", .. files]) is not null;
        var id = committed ? Git(folder, "rev-parse", "HEAD") : null;
        return id is null ? null : new WorkspaceCommit(id, Git(folder, ["status", "--porcelain", .. files]) is "");
    }

    private static bool IsRepository(string folder) => Git(folder, "rev-parse", "--is-inside-work-tree") is "true";

    /// <summary>Runs git in a folder and gives its output, or null when git is not there or fails.</summary>
    private static string? Git(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder };
        args.ToList().ForEach(start.ArgumentList.Add);
        try
        {
            using var git = Process.Start(start)!;
            var output = git.StandardOutput.ReadToEnd();
            git.StandardError.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? output.Trim() : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}

using System.Diagnostics;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange check workspace</c>: checks a workspace without its extract, for every pull request.
/// In a git repository it checks the files the repository holds and would hold, leaving out ignored ones such
/// as an extract kept beside an onboarding; elsewhere, every file in the folder. Exits 0 only when it passes.
/// </summary>
internal static class CheckCommand
{
    public static int Run(string workspace, TextWriter stdout)
    {
        var root = Path.GetFullPath(workspace);
        var result = WorkspaceCheck.Check(root, Files(root));
        result.Problems.ToList().ForEach(p => stdout.WriteLine($"{p.Code} in {p.File}: {p.Message}"));
        stdout.WriteLine($"Checked {Count(result.Onboardings, "onboarding")} and {Count(result.SourceProfiles, "source profile")}: {(result.Passed ? "no problems" : Count(result.Problems.Count, "problem"))}.");
        return result.Passed ? CliApp.Ok : CliApp.Failed;
    }

    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    /// <summary>The workspace's files, relative to it.</summary>
    private static IEnumerable<string> Files(string root) =>
        Git(root, "rev-parse", "--is-inside-work-tree") is "true"
            ? Git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", ".")!.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(f => File.Exists(Path.Combine(root, f)))
            : Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f));

    /// <summary>Runs git in the workspace and gives its output, or null when git is not there or fails.</summary>
    private static string? Git(string root, params string[] args)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = root };
        args.ToList().ForEach(start.ArgumentList.Add);
        try
        {
            using var git = Process.Start(start)!;
            var output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? output.Trim() : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}

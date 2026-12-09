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

    /// <summary>The workspace's files, relative to it: in a repository, those it holds or would hold.</summary>
    private static IEnumerable<string> Files(string root) =>
        GitRepository.Files(root) ?? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f));
}

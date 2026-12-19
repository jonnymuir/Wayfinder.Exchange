using System.Diagnostics;
using AwesomeAssertions;

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>Real git, for tests of a workspace kept in a repository.</summary>
internal static class Git
{
    public static string Run(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        args.ToList().ForEach(start.ArgumentList.Add);
        using var git = Process.Start(start)!;
        var output = git.StandardOutput.ReadToEnd().Trim();
        var error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, error);
        return output;
    }

    public static void Commit(string folder, string message, params string[] files)
    {
        Run(folder, ["add", .. files.Length == 0 ? ["."] : files]);
        Run(folder, "-c", "user.name=Test", "-c", "user.email=test@example.org", "commit", "--quiet", "-m", message);
    }

    /// <summary>A copy of the juggling club's workspace as a repository, with everything but its runs committed.</summary>
    public static string CommittedExample(string prefix)
    {
        var workspace = ExampleWorkspace.Copy(prefix);
        File.WriteAllText(Path.Combine(workspace, ".gitignore"), "runs/\n");
        Run(workspace, "init", "--quiet");
        Commit(workspace, "The juggling club");
        return workspace;
    }
}

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>Copies of the juggling club's workspace in a temporary folder, for tests that change it or move its extract.</summary>
internal static class ExampleWorkspace
{
    public const string Onboarding = "onboardings/juggling-club/onboarding.yaml";

    /// <summary>A copy of the whole workspace, extract included.</summary>
    public static string Copy(string prefix)
    {
        var source = Path.Combine("examples", "juggling-club");
        var target = Directory.CreateTempSubdirectory(prefix).FullName;
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return target;
    }

    /// <summary>Moves a copy's extract out of the workspace into a folder of its own, and returns that folder.</summary>
    public static string MoveExtractOut(string workspace)
    {
        var outside = Path.Combine(Directory.CreateTempSubdirectory("exchange-extract-outside").FullName, "juggling-club");
        Directory.Move(Path.Combine(workspace, "onboardings", "juggling-club", "extract"), outside);
        return outside;
    }
}

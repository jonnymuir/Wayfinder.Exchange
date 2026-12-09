namespace Wayfinder.Exchange.Cli;

/// <summary>
/// <c>wayfinder-exchange init folder</c>: starts a workspace repository. It writes <c>workspace.yaml</c> pinning
/// this version, a <c>.gitignore</c> that keeps extracts and run results out, a README saying how the repository
/// is classified, a <c>CODEOWNERS</c> to fill in, a workflow that checks every pull request without data, and
/// a workflow that loads an approved run from a runner inside the target's network.
/// It never overwrites: a folder that already holds any of them is refused.
/// </summary>
internal static class InitCommand
{
    /// <summary>Each template, and where it is written in the workspace.</summary>
    private static readonly (string Template, string Path)[] Files =
    [
        ("workspace.yaml", "workspace.yaml"),
        ("gitignore", ".gitignore"),
        ("README.md", "README.md"),
        ("CODEOWNERS", ".github/CODEOWNERS"),
        ("check.yml", ".github/workflows/check.yml"),
        ("load.yml", ".github/workflows/load.yml"),
    ];

    public static int Run(string folder, string? title, TextWriter stdout)
    {
        var root = Path.GetFullPath(folder);
        var existing = Files.Select(f => f.Path).Where(path => File.Exists(Path.Combine(root, path))).ToList();
        if (existing.Count > 0)
        {
            stdout.WriteLine($"'{root}' already holds {string.Join(", ", existing)}; init writes nothing over a file.");
            return CliApp.Failed;
        }

        foreach (var (template, path) in Files)
        {
            var target = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var name = title ?? Path.GetFileName(root);
            File.WriteAllText(target, Fill(Read(template), template.EndsWith(".yaml", StringComparison.Ordinal) ? name.Replace("'", "''", StringComparison.Ordinal) : name));
        }

        stdout.WriteLine($"A workspace on Wayfinder Exchange {ExchangeVersion.Current} is in {root}. Name its approvers in .github/CODEOWNERS.");
        return CliApp.Ok;
    }

    /// <summary>A template with this version and the title; a YAML template quotes the title, so it is escaped first.</summary>
    private static string Fill(string template, string title) =>
        template.Replace("{{version}}", ExchangeVersion.Current, StringComparison.Ordinal).Replace("{{title}}", title, StringComparison.Ordinal);

    private static string Read(string template)
    {
        using var stream = typeof(InitCommand).Assembly.GetManifestResourceStream($"Templates/{template}")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

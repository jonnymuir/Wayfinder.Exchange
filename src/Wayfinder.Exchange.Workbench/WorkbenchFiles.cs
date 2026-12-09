using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Workbench;

/// <summary>A file the onboarding reads: its role, where it is, and its path from the workspace's folder.</summary>
internal sealed record OnboardingFile(string Role, FileInfo Location, string Path)
{
    public string Text => File.ReadAllText(Location.FullName);
}

/// <summary>Reads the onboarding's files for the YAML view, and checks a save before it is written.</summary>
internal static class WorkbenchFiles
{
    /// <summary>The files the onboarding reads, by role; only the onboarding itself when it cannot be read far enough to find the rest.</summary>
    public static IReadOnlyList<OnboardingFile> Of(FileInfo onboarding, DirectoryInfo root)
    {
        IEnumerable<(string Role, string FullPath)> files;
        try
        {
            files = WorkspaceFile.Roles.Zip(Workspace.LoadFiles(onboarding.FullName).Paths);
        }
        catch (Exception ex) when (ex is WorkspaceYamlException or SourceReadException or IOException)
        {
            files = [(WorkspaceFile.Onboarding, onboarding.FullName)];
        }

        return [.. files.Select(f => new OnboardingFile(f.Role, new FileInfo(f.FullPath), Path.GetRelativePath(root.FullName, f.FullPath).Replace('\\', '/')))];
    }

    public static WorkbenchFile Read(OnboardingFile file, IReadOnlyList<BlueprintDiagnostic> problems)
    {
        var text = file.Text;
        var lines = problems.Where(p => p.File == file.Role)
            .Select(p => (Line: LineOf(text, p), Problem: p))
            .Where(p => p.Line is not null)
            .Select(p => new LineProblem(p.Line!.Value, "error", $"{p.Problem.Code}: {p.Problem.Message}"));
        return new WorkbenchFile(file.Role, file.Path, text, WorkspaceYaml.Hash(text), [.. lines]);
    }

    /// <summary>A problem's line: given as <c>line 3</c> when the text is not YAML, or found from its path.</summary>
    private static int? LineOf(string text, BlueprintDiagnostic problem) =>
        problem.Path.StartsWith("line ", StringComparison.Ordinal) && int.TryParse(problem.Path.AsSpan(5), out var line)
            ? line
            : WorkspaceFile.LineOf(text, problem.Path);

    /// <summary>The problem that stops a save, or null when it may be written: the file is one the onboarding reads, unchanged since it was read, and well-formed.</summary>
    public static BlueprintDiagnostic? Refusal(OnboardingFile? file, FileSave save)
    {
        if (file is null)
        {
            return new BlueprintDiagnostic("FILE_NOT_EDITABLE", save.Path, "The workbench edits only the files this onboarding reads.");
        }

        if (WorkspaceYaml.Hash(file.Text) != save.BaseHash)
        {
            return new BlueprintDiagnostic("FILE_CHANGED", save.Path, "The file changed since it was opened, perhaps by an agent, git or another editor. It has been reloaded; make the change again.") { File = file.Role };
        }

        try
        {
            Parse(file, save);
            return null;
        }
        catch (WorkspaceYamlException ex)
        {
            return Invalid(ex) with { File = file.Role };
        }
    }

    /// <summary>Text that is not the file it should be, as a problem on its line in that file.</summary>
    public static BlueprintDiagnostic Invalid(WorkspaceYamlException ex) =>
        new("YAML_INVALID", ex.Line is { } line ? $"line {line}" : "", ex.Message) { File = ex.What == "source profile" ? WorkspaceFile.Source : ex.What };

    /// <summary>Reads the text as the file's own model, so a misspelt key is refused as well as text that is not YAML.</summary>
    private static void Parse(OnboardingFile file, FileSave save) => _ = file.Role switch
    {
        WorkspaceFile.Workspace => (object)WorkspaceYaml.Deserialize<WorkspaceDefinition>(save.Text, "workspace"),
        WorkspaceFile.Onboarding => WorkspaceYaml.Deserialize<OnboardingDefinition>(save.Text, "onboarding"),
        WorkspaceFile.Mapping => WorkspaceYaml.Deserialize<OnboardingMapping>(save.Text, "mapping"),
        _ => WorkspaceYaml.Deserialize<SourceProfile>(save.Text, "source profile"),
    };
}

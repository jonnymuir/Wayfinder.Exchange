using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>An onboarding read from its workspace: the three files' text, and each extract file read.</summary>
public sealed record OnboardingInputs(string OnboardingYaml, string MappingYaml, string SourceYaml, IReadOnlyList<ExtractFile> Files)
{
    /// <summary>Where the mapping was read from, so a tool that edits it can write it back.</summary>
    public string? MappingPath { get; init; }

    /// <summary>The workspace's files a run reads besides the extract: <c>workspace.yaml</c>, the onboarding, the mapping and the source profile.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>The commit of the workspace's repository the files were read from, when they are in one; the run record names it.</summary>
    public WorkspaceCommit? Commit { get; init; }
}

/// <summary>
/// The commit a run's files were read from: its id, and whether every file the run read is exactly as
/// committed. What was reviewed is a clean commit.
/// </summary>
public sealed record WorkspaceCommit(string Id, bool Clean);

/// <summary>
/// Reads an onboarding and everything it builds on from a workspace: the folder holding
/// <c>workspace.yaml</c>, found by walking up from the onboarding. The mapping is relative to the
/// onboarding, the source profile to the mapping, and every path must stay inside the workspace, so an
/// onboarding cannot read files it does not hold. Extract files are CSV or TSV, and are relative to the
/// extract folder: the one given, so the extract can be kept outside the workspace and its repository, or
/// else the <c>extract</c> folder beside the onboarding. They must stay inside that folder.
/// </summary>
public static class Workspace
{
    public const string MarkerFile = "workspace.yaml";

    /// <summary>The extract folder beside an onboarding, when none is given.</summary>
    public const string DefaultExtractFolder = "extract";

    public static OnboardingInputs Load(string onboardingPath, string? extractFolder = null)
    {
        var (folder, onboardingFile) = WorkspaceFolder.Locate(onboardingPath);
        var inputs = LoadFiles(folder, onboardingFile);
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding");
        return inputs with { Files = folder.Extract(onboardingFile, onboarding, extractFolder) };
    }

    /// <summary>An onboarding's three files without its extract, for checking them where the extract is not.</summary>
    public static OnboardingInputs LoadFiles(string onboardingPath)
    {
        var (folder, onboardingFile) = WorkspaceFolder.Locate(onboardingPath);
        return LoadFiles(folder, onboardingFile);
    }

    private static OnboardingInputs LoadFiles(WorkspaceFolder folder, FileInfo onboardingFile)
    {
        var onboardingYaml = File.ReadAllText(onboardingFile.FullName);
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(onboardingYaml, "onboarding");
        var mappingFile = folder.Resolve(onboardingFile, onboarding.Mapping);
        var mappingYaml = File.ReadAllText(mappingFile.FullName);
        var mapping = WorkspaceYaml.Deserialize<OnboardingMapping>(mappingYaml, "mapping");
        var sourceFile = folder.Resolve(mappingFile, mapping.Source);
        var sourceYaml = File.ReadAllText(sourceFile.FullName);
        return new OnboardingInputs(onboardingYaml, mappingYaml, sourceYaml, [])
        {
            MappingPath = mappingFile.FullName,
            Paths = [Path.Combine(folder.Root.FullName, MarkerFile), onboardingFile.FullName, mappingFile.FullName, sourceFile.FullName],
        };
    }

    /// <summary>
    /// Checks that a folder is a workspace that runs on this version of Exchange, before serving tools in it.
    /// </summary>
    /// <exception cref="SourceReadException">The folder holds no <c>workspace.yaml</c>, or it pins another version.</exception>
    public static void Check(string workspaceFolder)
    {
        ArgumentNullException.ThrowIfNull(workspaceFolder);
        if (!File.Exists(Path.Combine(workspaceFolder, MarkerFile)))
        {
            throw new SourceReadException("WORKSPACE_NOT_FOUND", $"'{workspaceFolder}' holds no {MarkerFile}.");
        }

        WorkspaceFolder.Locate(Path.Combine(workspaceFolder, MarkerFile));
    }

    /// <summary>Only an onboarding's extract files, for profiling before a mapping exists.</summary>
    public static IReadOnlyList<ExtractFile> LoadExtract(string onboardingPath, string? extractFolder = null)
    {
        var (folder, onboardingFile) = WorkspaceFolder.Locate(onboardingPath);
        return folder.Extract(onboardingFile, WorkspaceYaml.Deserialize<OnboardingDefinition>(File.ReadAllText(onboardingFile.FullName), "onboarding"), extractFolder);
    }
}

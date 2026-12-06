using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>An onboarding read from its workspace: the three files' text, and each extract file read.</summary>
public sealed record OnboardingInputs(string OnboardingYaml, string MappingYaml, string SourceYaml, IReadOnlyList<ExtractFile> Files)
{
    /// <summary>Where the mapping was read from, so a tool that edits it can write it back.</summary>
    public string? MappingPath { get; init; }
}

/// <summary>
/// Reads an onboarding and everything it builds on from a workspace: the folder holding
/// <c>workspace.yaml</c>, found by walking up from the onboarding. The mapping is relative to the
/// onboarding, the source profile to the mapping, and every path must stay inside the workspace, so an
/// onboarding cannot read files it does not hold. Extract files are CSV or TSV.
/// </summary>
public static class Workspace
{
    public const string MarkerFile = "workspace.yaml";

    public static OnboardingInputs Load(string onboardingPath)
    {
        ArgumentNullException.ThrowIfNull(onboardingPath);
        var onboardingFile = Path.GetFullPath(onboardingPath);
        var root = RootOf(onboardingFile);
        var onboardingYaml = File.ReadAllText(onboardingFile);
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(onboardingYaml, "onboarding");
        var mappingFile = Inside(root, onboardingFile, onboarding.Mapping);
        var mappingYaml = File.ReadAllText(mappingFile);
        var mapping = WorkspaceYaml.Deserialize<OnboardingMapping>(mappingYaml, "mapping");
        var sourceYaml = File.ReadAllText(Inside(root, mappingFile, mapping.Source));
        var files = onboarding.Files.OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(file => new ExtractFile(file.Key, Read(Inside(root, onboardingFile, file.Value)))).ToList();
        return new OnboardingInputs(onboardingYaml, mappingYaml, sourceYaml, files) { MappingPath = mappingFile };
    }

    private static string RootOf(string file)
    {
        for (var folder = Path.GetDirectoryName(file); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (File.Exists(Path.Combine(folder, MarkerFile)))
            {
                return folder;
            }
        }

        throw new SourceReadException("WORKSPACE_NOT_FOUND", $"No {MarkerFile} in any folder above '{file}'.");
    }

    private static string Inside(string root, string relativeTo, string path)
    {
        var full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(relativeTo)!, path));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? full
            : throw new SourceReadException("WORKSPACE_PATH_OUTSIDE", $"'{path}' is outside the workspace.");
    }

    private static RawBatchSnapshot Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Path.GetExtension(path).ToUpperInvariant() switch
        {
            ".CSV" => CsvSourceReader.Read(stream),
            ".TSV" => CsvSourceReader.Read(stream, '\t'),
            _ => throw new SourceReadException("UNSUPPORTED_FILE_TYPE", $"'{Path.GetFileName(path)}': an extract file is .csv or .tsv."),
        };
    }
}

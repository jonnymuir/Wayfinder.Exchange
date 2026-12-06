using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A workspace's folder: it resolves paths relative to a file in it, refusing any that lead outside, and reads extract files.</summary>
internal sealed record WorkspaceFolder(DirectoryInfo Root)
{
    /// <summary>The workspace a file is in: the nearest folder above it holding <c>workspace.yaml</c>.</summary>
    public static (WorkspaceFolder Folder, FileInfo File) Locate(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var file = new FileInfo(path);
        for (var folder = file.Directory; folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, Workspace.MarkerFile)))
            {
                return (new WorkspaceFolder(folder), file);
            }
        }

        throw new SourceReadException("WORKSPACE_NOT_FOUND", $"No {Workspace.MarkerFile} in any folder above '{file.FullName}'.");
    }

    public FileInfo Resolve(FileInfo relativeTo, string path) => new(WorkspacePaths.Check(Root, Path.Combine(relativeTo.DirectoryName!, path), path));

    public IReadOnlyList<ExtractFile> Extract(FileInfo onboardingFile, OnboardingDefinition onboarding) =>
        [.. onboarding.Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(file => new ExtractFile(file.Key, Read(Resolve(onboardingFile, file.Value))))];

    private static RawBatchSnapshot Read(FileInfo file)
    {
        using var stream = file.OpenRead();
        return file.Extension.ToUpperInvariant() switch
        {
            ".CSV" => CsvSourceReader.Read(stream),
            ".TSV" => CsvSourceReader.Read(stream, '\t'),
            _ => throw new SourceReadException("UNSUPPORTED_FILE_TYPE", $"'{file.Name}': an extract file is .csv or .tsv."),
        };
    }
}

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
            var marker = Path.Combine(folder.FullName, Workspace.MarkerFile);
            if (File.Exists(marker))
            {
                CheckVersion(WorkspaceYaml.Deserialize<WorkspaceDefinition>(File.ReadAllText(marker), "workspace"));
                return (new WorkspaceFolder(folder), file);
            }
        }

        throw new SourceReadException("WORKSPACE_NOT_FOUND", $"No {Workspace.MarkerFile} in any folder above '{file.FullName}'.");
    }

    /// <summary>A workspace runs only on the version of Wayfinder Exchange it pins.</summary>
    private static void CheckVersion(WorkspaceDefinition workspace)
    {
        if (string.IsNullOrWhiteSpace(workspace.Exchange))
        {
            throw new SourceReadException("EXCHANGE_VERSION_MISSING", $"{Workspace.MarkerFile} does not say which version of Wayfinder Exchange it runs on; add 'exchange: {ExchangeVersion.Current}'.");
        }

        if (workspace.Exchange != ExchangeVersion.Current)
        {
            throw new SourceReadException("EXCHANGE_VERSION_MISMATCH", $"The workspace runs on Wayfinder Exchange {workspace.Exchange}, and this is {ExchangeVersion.Current}. Use that version, or change {Workspace.MarkerFile} in a reviewed change and compare a run before and after.");
        }
    }

    public FileInfo Resolve(FileInfo relativeTo, string path) => new(WorkspacePaths.Check(Root, Path.Combine(relativeTo.DirectoryName!, path), path));

    /// <summary>
    /// An onboarding's own extract is the operator's, not an upload, so it may have any number of rows and be
    /// any size: it is read a row at a time. The limits on columns and cell length still apply.
    /// </summary>
    public static readonly SourceLimits ExtractLimits = SourceLimits.Default with { MaxRows = int.MaxValue, MaxFileBytes = long.MaxValue };

    /// <summary>The extract's files, relative to <paramref name="extractFolder"/>, or else to the extract folder beside the onboarding.</summary>
    public IReadOnlyList<ExtractFile> Extract(FileInfo onboardingFile, OnboardingDefinition onboarding, string? extractFolder)
    {
        var folder = new DirectoryInfo(extractFolder ?? Resolve(onboardingFile, Workspace.DefaultExtractFolder).FullName);
        return [.. onboarding.Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(file => Read(file.Key, new FileInfo(WorkspacePaths.InsideExtract(folder, file.Value))))];
    }

    /// <summary>An extract file, read as its extension says: comma separated for .csv, tab separated for .tsv.</summary>
    internal static ExtractFile Read(string name, FileInfo file) => file.Extension.ToUpperInvariant() switch
    {
        ".CSV" => ExtractFile.Read(name, file, ',', ExtractLimits),
        ".TSV" => ExtractFile.Read(name, file, '\t', ExtractLimits),
        _ => throw new SourceReadException("UNSUPPORTED_FILE_TYPE", $"'{file.Name}': an extract file is .csv or .tsv."),
    };
}

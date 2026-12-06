using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A package read from its folder: its text, its blueprint's text, and each extract file read.</summary>
public sealed record OnboardingInputs(string PackageYaml, string BlueprintYaml, IReadOnlyList<ExtractFile> Files);

/// <summary>
/// Reads a package and everything it names from disk. Every path is relative to the package's folder
/// and must stay inside it, so a package cannot read files it does not hold. Extract files are CSV or TSV.
/// </summary>
public static class OnboardingFolder
{
    public static OnboardingInputs Load(string packagePath)
    {
        ArgumentNullException.ThrowIfNull(packagePath);
        var folder = Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(packagePath))!);
        var packageYaml = File.ReadAllText(packagePath);
        var package = OnboardingPackageYaml.Deserialize(packageYaml);
        var files = package.Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(file => new ExtractFile(file.Key, Read(Inside(folder, file.Value)))).ToList();
        return new OnboardingInputs(packageYaml, File.ReadAllText(Inside(folder, package.Blueprint)), files);
    }

    private static string Inside(string folder, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(folder, relative));
        return full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? full
            : throw new SourceReadException("PACKAGE_PATH_OUTSIDE", $"'{relative}' is outside the package's folder.");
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

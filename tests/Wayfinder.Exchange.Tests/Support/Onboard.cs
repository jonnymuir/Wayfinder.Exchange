using System.Text;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>
/// Runs a source profile over CSV text as a small onboarding, for tests of how an extract is read. Unless a
/// test gives its own mapping, each file fills a table of its own, column for column, keyed by the file's key.
/// </summary>
public static class Onboard
{
    public static OnboardingRun Run(string sourceYaml, IEnumerable<(string File, string Csv)> files, string? mappingYaml = null, string onboardingExtra = "")
    {
        var extract = files.Select(f => new ExtractFile(f.File, CsvSourceReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(f.Csv))))).ToList();
        var onboarding = $"key: test\nversion: 1\nmapping: mapping.yaml\nfiles:\n{string.Concat(extract.Select(f => $"  {f.Name}: {f.Name}.csv\n"))}{onboardingExtra}";
        return OnboardingRunner.Run(new OnboardingInputs(onboarding, mappingYaml ?? Copying(sourceYaml), sourceYaml, extract), TimeProvider.System);
    }

    /// <summary>The source rows of one file read with a source profile.</summary>
    public static SimulationResult Read(string sourceYaml, params (string File, string Csv)[] files) => Run(sourceYaml, files).Result.Sources;

    /// <summary>A mapping that copies every file into a table of the same name.</summary>
    private static string Copying(string sourceYaml)
    {
        var profile = WorkspaceYaml.Deserialize<SourceProfile>(sourceYaml, "source profile");
        var tables = profile.Files.Select(file =>
            $"  {file.Key}:\n    from: {file.Key}\n    key: {file.Value.Key ?? file.Value.Columns.Keys.First()}\n    columns:\n" +
            string.Concat(file.Value.Columns.Keys.Select(column => $"      {column}: {column}\n")));
        return $"key: copy\nversion: 1\nsource: source.yaml\ntargets:\n{string.Concat(tables)}";
    }

    public static SimulatedRow Row(this SimulationResult result, string rowKey) =>
        result.RecordSets.SelectMany(r => r.Rows).Single(r => r.RowKey == rowKey);

    public static IEnumerable<string> Codes(this SimulatedRow row) => row.Issues.Select(i => i.Code);
}

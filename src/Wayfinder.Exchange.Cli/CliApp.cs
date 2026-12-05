using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Cli;

/// <summary>
/// The <c>wayfinder-exchange</c> command line. Exit codes: 0 when the blueprint is valid and the
/// batch completed (rows needing attention are a normal outcome), 1 when the blueprint is invalid,
/// the file cannot be read or the batch is rejected, 2 for a usage mistake.
/// </summary>
public static class CliApp
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Usage = 2;

    private const string UsageText = """
        Usage:
          wayfinder-exchange validate <blueprint.yaml>
          wayfinder-exchange simulate <source.csv|.tsv|.xlsx> <blueprint.yaml> [--out <result.json>]
        """;

    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            return args switch
            {
                ["validate", var blueprint] => Validate(blueprint, stdout),
                ["simulate", var source, var blueprint] => Simulate(source, blueprint, null, stdout),
                ["simulate", var source, var blueprint, "--out", var output] => Simulate(source, blueprint, output, stdout),
                _ => WriteUsage(stderr),
            };
        }
        catch (Exception ex) when (ex is MappingBlueprintYamlException or SourceReadException or IOException or UnauthorizedAccessException)
        {
            var code = ex is SourceReadException read ? $"{read.Code}: " : "";
            stderr.WriteLine($"{code}{ex.Message}");
            return Failed;
        }
    }

    private static int Validate(string blueprintPath, TextWriter stdout)
    {
        var diagnostics = MappingBlueprintValidator.Validate(MappingBlueprintYaml.Deserialize(File.ReadAllText(blueprintPath)));
        WriteDiagnostics(diagnostics, stdout);
        return diagnostics.Count == 0 ? Ok : Failed;
    }

    private static int Simulate(string sourcePath, string blueprintPath, string? outputPath, TextWriter stdout)
    {
        var readSource = ReaderFor(sourcePath);
        if (readSource is null)
        {
            stdout.WriteLine($"Unsupported source file type '{Path.GetExtension(sourcePath)}'. Use .csv, .tsv or .xlsx.");
            return Usage;
        }

        SimulationResult result;
        try
        {
            using var source = File.OpenRead(sourcePath);
            result = BatchSimulator.Simulate(File.ReadAllText(blueprintPath), readSource(source));
        }
        catch (InvalidMappingBlueprintException ex)
        {
            WriteDiagnostics(ex.Diagnostics, stdout);
            return Failed;
        }

        var json = SimulationResultJson.Serialize(result);
        if (outputPath is null)
        {
            stdout.WriteLine(json);
        }
        else
        {
            File.WriteAllText(outputPath, json + "\n");
            stdout.WriteLine(Describe(result));
        }

        return result.Status == BatchStatus.Completed ? Ok : Failed;
    }

    private static Func<Stream, RawBatchSnapshot>? ReaderFor(string path) =>
        Path.GetExtension(path).ToUpperInvariant() switch
        {
            ".CSV" => stream => CsvSourceReader.Read(stream),
            ".TSV" => stream => CsvSourceReader.Read(stream, '\t'),
            ".XLSX" => stream => XlsxSourceReader.Read(stream),
            _ => null,
        };

    private static string Describe(SimulationResult result)
    {
        var s = result.Summary;
        string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        return $"{result.Status}: {N(s.TotalRows)} rows, {N(s.CleanRows)} clean, {N(s.WarningRows)} with warnings, "
            + $"{N(s.ErrorRows)} with errors, {N(s.HeldRows)} held; {N(s.CommittableAggregates)} aggregates committable, {N(s.HeldAggregates)} held.";
    }

    private static void WriteDiagnostics(IReadOnlyList<BlueprintDiagnostic> diagnostics, TextWriter stdout)
    {
        if (diagnostics.Count == 0)
        {
            stdout.WriteLine("The blueprint is valid.");
            return;
        }

        foreach (var diagnostic in diagnostics)
        {
            stdout.WriteLine($"{diagnostic.Code} at {diagnostic.Path}: {diagnostic.Message}");
        }
    }

    private static int WriteUsage(TextWriter stderr)
    {
        stderr.WriteLine(UsageText);
        return Usage;
    }
}

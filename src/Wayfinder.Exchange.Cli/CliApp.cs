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
          wayfinder-exchange run <onboarding.yaml> [--out <folder>] [--target-env <VARIABLE>] [--load]
          wayfinder-exchange compare <run folder> <run folder> [--out <comparison.json>]
          wayfinder-exchange workbench <onboarding.yaml> [--port <port>] [--target-env <VARIABLE>]
        """;

    private static readonly Dictionary<string, Func<Stream, RawBatchSnapshot>> SourceReaders = new(StringComparer.OrdinalIgnoreCase)
    {
        [".csv"] = stream => CsvSourceReader.Read(stream),
        [".tsv"] = stream => CsvSourceReader.Read(stream, '\t'),
        [".xlsx"] = stream => XlsxSourceReader.Read(stream),
    };

    private sealed record Terminal(TextWriter Out, TextWriter Error);

    private sealed record SimulateCommand(string Source, string Blueprint, string? Output);

    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        var terminal = new Terminal(stdout, stderr);
        try
        {
            return args switch
            {
                ["validate", var blueprint] => Validate(blueprint, stdout),
                ["simulate", var source, var blueprint] => Simulate(new SimulateCommand(source, blueprint, null), terminal),
                ["simulate", var source, var blueprint, "--out", var output] => Simulate(new SimulateCommand(source, blueprint, output), terminal),
                ["compare", var before, var after] => CompareCommand.Run(before, after, null, terminal.Out),
                ["compare", var before, var after, "--out", var output] => CompareCommand.Run(before, after, output, terminal.Out),
                ["workbench", var onboarding, ..] when WorkbenchCommand.Parse([.. args.Skip(2)]) is { } options => WorkbenchCommand.Run(onboarding, options, terminal.Out),
                ["run", var onboarding, ..] when RunOptions.Parse([.. args.Skip(2)]) is { } parsed => RunCommand.Run(onboarding, parsed, terminal.Out, clock ?? TimeProvider.System),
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

    private static int Simulate(SimulateCommand command, Terminal terminal)
    {
        var extension = Path.GetExtension(command.Source);
        if (!SourceReaders.TryGetValue(extension, out var readSource))
        {
            terminal.Error.WriteLine($"Unsupported source file type '{extension}'. Use .csv, .tsv or .xlsx.");
            return Usage;
        }

        SimulationResult result;
        try
        {
            using var source = File.OpenRead(command.Source);
            result = BatchSimulator.Simulate(File.ReadAllText(command.Blueprint), readSource(source));
        }
        catch (InvalidMappingBlueprintException ex)
        {
            WriteDiagnostics(ex.Diagnostics, terminal.Out);
            return Failed;
        }

        WriteResult(result, command.Output, terminal.Out);
        return result.Status == BatchStatus.Completed ? Ok : Failed;
    }

    /// <summary>Writes the result JSON to the output file with a one-line summary, or to stdout when there is no file.</summary>
    private static void WriteResult(SimulationResult result, string? outputPath, TextWriter stdout)
    {
        var json = SimulationResultJson.Serialize(result);
        if (outputPath is null)
        {
            stdout.WriteLine(json);
            return;
        }

        File.WriteAllText(outputPath, json + "\n");
        stdout.WriteLine(Describe(result));
    }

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

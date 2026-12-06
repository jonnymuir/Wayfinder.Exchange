using System.Globalization;
using FluentAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>
/// The worked examples in docs/examples are golden fixtures: the same file and blueprint must always
/// give exactly the committed result, on any machine, in any culture. The membership example is a
/// two-sheet workbook, built from one CSV per sheet and written next to the test output as
/// <c>examples/membership/membership.xlsx</c>, so the CLI can be run against it.
/// </summary>
public class DeterminismTests
{
    public static TheoryData<string> Examples => ["contributions", "membership"];

    private static string Folder(string example) => Path.Combine("examples", example);

    private static string Blueprint(string example) => Path.Combine(Folder(example), $"{example}.yaml");

    private static string SourceFile(string example)
    {
        if (example != "membership")
        {
            return Path.Combine(Folder(example), $"{example}.csv");
        }

        var workbook = Path.Combine(Folder(example), "membership.xlsx");
        File.WriteAllBytes(workbook, ExampleWorkbook.Build(Folder(example), "Members", "Salaries"));
        return workbook;
    }

    private static string SimulateExample(string example)
    {
        var path = SourceFile(example);
        using var source = File.OpenRead(path);
        var snapshot = path.EndsWith(".xlsx", StringComparison.Ordinal) ? XlsxSourceReader.Read(source) : CsvSourceReader.Read(source);
        return SimulationResultJson.Serialize(BatchSimulator.Simulate(File.ReadAllText(Blueprint(example)), snapshot)) + "\n";
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void A_worked_example_gives_exactly_the_committed_result(string example)
    {
        SimulateExample(example).Should().Be(File.ReadAllText(Path.Combine(Folder(example), "expected-result.json")));
    }

    [Theory]
    [InlineData("contributions", "tr-TR")]
    [InlineData("contributions", "de-DE")]
    [InlineData("membership", "ar-SA")]
    [InlineData("membership", "tr-TR")]
    public void The_result_does_not_depend_on_the_machine_culture(string example, string culture)
    {
        var expected = SimulateExample(example);
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);

            SimulateExample(example).Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = original;
        }
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void The_cli_writes_the_same_result_the_library_gives(string example)
    {
        var output = Path.Combine(Path.GetTempPath(), $"exchange-{Guid.NewGuid():N}.json");
        try
        {
            var code = CliApp.Run(["simulate", SourceFile(example), Blueprint(example), "--out", output], TextWriter.Null, TextWriter.Null);

            code.Should().Be(CliApp.Ok);
            File.ReadAllText(output).Should().Be(SimulateExample(example));
        }
        finally
        {
            File.Delete(output);
        }
    }
}

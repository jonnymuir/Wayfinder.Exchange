using System.Globalization;
using FluentAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>
/// The worked example in docs/examples is the golden fixture: the same file and blueprint must
/// always give exactly the committed result, on any machine, in any culture.
/// </summary>
public class DeterminismTests
{
    private static readonly string Example = Path.Combine("examples", "contributions");

    private static string SimulateExample()
    {
        using var source = File.OpenRead(Path.Combine(Example, "contributions.csv"));
        var result = BatchSimulator.Simulate(File.ReadAllText(Path.Combine(Example, "contributions.yaml")), CsvSourceReader.Read(source));
        return SimulationResultJson.Serialize(result) + "\n";
    }

    [Fact]
    public void The_worked_example_gives_exactly_the_committed_result()
    {
        SimulateExample().Should().Be(File.ReadAllText(Path.Combine(Example, "expected-result.json")));
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    public void The_result_does_not_depend_on_the_machine_culture(string culture)
    {
        var expected = SimulateExample();
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);

            SimulateExample().Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void The_cli_writes_the_same_result_the_library_gives()
    {
        var output = Path.Combine(Path.GetTempPath(), $"exchange-{Guid.NewGuid():N}.json");
        try
        {
            var code = CliApp.Run(
                ["simulate", Path.Combine(Example, "contributions.csv"), Path.Combine(Example, "contributions.yaml"), "--out", output],
                TextWriter.Null,
                TextWriter.Null);

            code.Should().Be(CliApp.Ok);
            File.ReadAllText(output).Should().Be(SimulateExample());
        }
        finally
        {
            File.Delete(output);
        }
    }
}

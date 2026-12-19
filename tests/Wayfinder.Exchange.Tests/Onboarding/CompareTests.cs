using AwesomeAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>Comparing two runs shows exactly what moved, and only that: inputs, counts, checks and rows.</summary>
public class CompareTests
{
    private static readonly OnboardingInputs Inputs = Workspace.Load(Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml"));

    private static (string Run, string Result) Json(OnboardingInputs inputs)
    {
        var run = OnboardingRunner.Run(inputs, TimeProvider.System);
        return (run.Record.ToJson(), run.Result.ToJson());
    }

    private static RunComparison Compare(OnboardingInputs before, OnboardingInputs after)
    {
        var (b, a) = (Json(before), Json(after));
        return RunComparison.Compare(b.Run, b.Result, a.Run, a.Result);
    }

    private static OnboardingInputs WithoutOverrides() => Inputs with
    {
        OnboardingYaml = Inputs.OnboardingYaml[..Inputs.OnboardingYaml.IndexOf("overrides:", StringComparison.Ordinal)]
            + Inputs.OnboardingYaml[Inputs.OnboardingYaml.IndexOf("controls:", StringComparison.Ordinal)..],
    };

    [Fact]
    public void Adding_the_overrides_shows_the_counts_checks_and_rows_they_fixed()
    {
        var comparison = Compare(WithoutOverrides(), Inputs);

        comparison.Inputs.Should().ContainSingle(i => i.Name == "onboarding");
        comparison.Counts.Should().Contain(new CountChange("people would load", 7, 10)).And.Contain(new CountChange("issue BORN_BEFORE_1900", 1, 0));
        comparison.Checks.Should().Contain(new CheckChange("control Members in OldClub", "7, off by -3", "10, reconciled"));
        comparison.Rows.Should().ContainEquivalentOf(new RowChange("people", "JC0004", "members!R5", "Error to Clean", [new ValueChange("date_of_birth", "1887-02-14", "1987-02-14")]));
        comparison.Rows.Should().ContainEquivalentOf(new RowChange("payments", "R1012", "payments!R13", "added (Clean)", []));
    }

    [Fact]
    public void A_changed_transform_lists_each_value_it_changed()
    {
        var mapping = Inputs.MappingYaml.Replace("first_name:    trim(firstName)", "first_name:    upper(trim(firstName))", StringComparison.Ordinal);

        var comparison = Compare(Inputs, Inputs with { MappingYaml = mapping });

        comparison.Inputs.Should().ContainSingle().Which.Name.Should().Be("mapping");
        comparison.Rows.Should().HaveCount(10).And.OnlyContain(r => r.Table == "people" && r.Change == "changed" && r.Values.Single().Column == "first_name");
        comparison.Rows.Single(r => r.Key == "JC0001").Values.Single().Should().Be(new ValueChange("first_name", "Ada", "ADA"));
    }

    [Fact]
    public void A_run_on_another_version_of_exchange_says_so()
    {
        var (run, result) = Json(Inputs);
        var older = run.Replace($"\"exchange\": \"{ExchangeVersion.Current}\"", "\"exchange\": \"0.0.9\"", StringComparison.Ordinal);

        var comparison = RunComparison.Compare(older, result, run, result);

        comparison.Inputs.Should().ContainSingle().Which.Should().Be(new InputChange("exchange", "0.0.9", ExchangeVersion.Current));
    }

    [Fact]
    public void Two_runs_of_the_same_inputs_compare_as_nothing_moved()
    {
        var output = Directory.CreateTempSubdirectory("exchange-compare").FullName;
        var onboarding = Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml");
        CliApp.Run(["run", onboarding, "--out", Path.Combine(output, "1")], TextWriter.Null, TextWriter.Null);
        CliApp.Run(["run", onboarding, "--out", Path.Combine(output, "2")], TextWriter.Null, TextWriter.Null);
        using var stdout = new StringWriter();

        CliApp.Run(["compare", Path.Combine(output, "1"), Path.Combine(output, "2")], stdout, TextWriter.Null).Should().Be(CliApp.Ok);

        stdout.ToString().Should().EndWith("  nothing moved\n");
    }

    private static readonly string[] Notes = ["a", "b"];
    private static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>
    /// A result too large to read in one go: a large block of source rows to pass over, then target rows, each
    /// table's rows given by <paramref name="rows"/> as key and amount.
    /// </summary>
    private static string LargeResult(params (string Table, IEnumerable<(string Key, decimal Amount)> Rows)[] tables) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            onboardingKey = "large",
            sources = new { recordSets = new[] { new { key = "members", rows = Enumerable.Range(1, 20_000).Select(n => new { rowKey = $"members!R{n}", values = new { note = "x" } }) } } },
            targets = tables.Select(t => new
            {
                table = t.Table,
                rows = t.Rows.Select((r, i) => new { key = r.Key, sourceRow = $"{t.Table}!R{i + 2}", status = "Clean", values = new { amount = r.Amount, notes = Notes } }),
            }),
        }, Indented);

    private static IEnumerable<(string, decimal)> Payments(int count) => Enumerable.Range(1, count).Select(n => ($"R{n}", 45.00m));

    [Fact]
    public void Results_too_large_to_read_at_once_compare_row_by_row_with_each_change_where_it_is()
    {
        var before = LargeResult(("payments", Payments(20_000)));
        var after = LargeResult(("payments", Payments(20_000)
            .Where(r => r.Item1 != "R7000")
            .Select(r => r.Item1 == "R5000" ? (r.Item1, 99.00m) : r)
            .Append(("R20001", 10.00m))));

        var comparison = RunComparison.Compare("{}", before, "{}", after);

        before.Length.Should().BeGreaterThan(1 << 20);
        comparison.Rows.Select(r => $"{r.Key}: {r.Change}").Should().Equal("R5000: changed", "R7000: removed (was Clean)", "R20001: added (Clean)");
        comparison.Rows[0].Values.Should().Equal(new ValueChange("amount", "45.00", "99.00"));
        comparison.RowsNotListed.Should().Be(0);
    }

    [Fact]
    public void More_changes_than_are_listed_give_the_first_in_table_and_row_order_and_count_the_rest()
    {
        var before = LargeResult(("people", Payments(150)), ("payments", Payments(150)));
        var after = LargeResult(("people", Payments(150).Select(r => (r.Item1, 1m))), ("payments", Payments(150).Select(r => (r.Item1, 2m))));

        var comparison = RunComparison.Compare("{}", before, "{}", after);

        comparison.Rows.Should().HaveCount(RunComparison.MaxRows);
        comparison.RowsNotListed.Should().Be(100);
        comparison.Rows.Take(150).Should().OnlyContain(r => r.Table == "people");
        comparison.Rows.Select(r => $"{r.Table} {r.Key}").Take(3).Should().Equal("people R1", "people R2", "people R3");
        comparison.Rows[^1].Should().Match<RowChange>(r => r.Table == "payments" && r.Key == "R50");
    }
}

using System.Globalization;
using AwesomeAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>
/// The juggling club, target shaped: OldClub's three files fill the new system's four tables through a
/// source profile, a mapping and an onboarding; overrides apply by business key; every check holds; and
/// the output is byte-identical every time.
/// </summary>
public class OnboardingTests
{
    private static readonly string WorkspaceFolder = Path.Combine("examples", "juggling-club");
    private static readonly string Folder = Path.Combine(WorkspaceFolder, "onboardings", "juggling-club");
    private static readonly string OnboardingFile = Path.Combine(Folder, "onboarding.yaml");
    private static readonly OnboardingInputs Inputs = Wayfinder.Exchange.Onboarding.Workspace.Load(OnboardingFile);

    internal sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    }

    private static OnboardingRun Run(OnboardingInputs? inputs = null) => OnboardingRunner.Run(inputs ?? Inputs, new FixedClock());

    private static OnboardingInputs WithOnboarding(string yaml) => Inputs with { OnboardingYaml = yaml };

    private static OnboardingInputs WithMapping(string yaml) => Inputs with { MappingYaml = yaml };

    private static string WithoutOverrides(string yaml) =>
        yaml[..yaml.IndexOf("overrides:", StringComparison.Ordinal)] + yaml[yaml.IndexOf("controls:", StringComparison.Ordinal)..];

    [Fact]
    public void The_cli_runs_the_onboarding_and_writes_exactly_the_committed_result_and_run_record()
    {
        var output = Directory.CreateTempSubdirectory("exchange-run").FullName;
        using var stdout = new StringWriter();

        var exit = CliApp.Run(["run", OnboardingFile, "--out", output], stdout, TextWriter.Null, new FixedClock());

        exit.Should().Be(CliApp.Ok, stdout.ToString());
        File.ReadAllText(Path.Combine(output, "result.json")).Should().Be(File.ReadAllText(Path.Combine(Folder, "expected-result.json")));
        File.ReadAllText(Path.Combine(output, "run.json")).Should().Be(File.ReadAllText(Path.Combine(Folder, "expected-run.json")));
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    public void The_result_does_not_depend_on_the_machine_culture(string culture)
    {
        var expected = Run().Result.ToJson();
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);

            Run().Result.ToJson().Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void One_file_fills_two_tables_and_every_row_points_at_the_person_it_belongs_to()
    {
        var run = Run();
        var person = run.Result.Targets.Single(t => t.Table == "people").Rows.Single(r => r.Key == "JC0004");

        person.Id.Should().MatchRegex("^[0-9a-f]{8}-[0-9a-f]{4}-8[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$");
        person.Values["date_of_birth"].Should().Be(new DateOnly(1987, 2, 14));
        person.Values["source_system"].Should().Be("OldClub");
        foreach (var table in new[] { "memberships", "addresses", "payments" })
        {
            run.Result.Targets.Single(t => t.Table == table).Rows.Should().Contain(r => Equals(r.Values["person_id"], person.Values["id"]), table);
        }

        run.Result.Targets.Single(t => t.Table == "addresses").Rows.Select(r => r.Values["postcode"]).Should().Contain("LS6 2AB");
    }

    [Fact]
    public void An_allocated_id_is_the_same_on_every_run_and_differs_between_onboardings()
    {
        string IdOf(OnboardingRun run) => run.Result.Targets.Single(t => t.Table == "people").Rows.Single(r => r.Key == "JC0001").Id!;

        IdOf(Run()).Should().Be(IdOf(Run()));
        IdOf(Run(WithOnboarding(Inputs.OnboardingYaml.Replace("key: juggling-club", "key: second-club", StringComparison.Ordinal)))).Should().NotBe(IdOf(Run()));
    }

    [Fact]
    public void Without_its_overrides_the_rules_controls_reconciliation_and_examples_all_say_what_is_wrong()
    {
        var record = Run(WithOnboarding(WithoutOverrides(Inputs.OnboardingYaml))).Record;

        record.Passed.Should().BeFalse();
        record.IssuesByCode.Keys.Should().Contain(["BORN_BEFORE_1900", "UNMAPPED_CODE", "INVALID_DECIMAL"]);
        record.Checks.Controls.Single(c => c.Name == "Members in OldClub").Difference.Should().Be(-3);
        record.Checks.Reconciliations.Single().Groups.Should().BeEquivalentTo([new ReconcileGroup("2026-01", 375m, 240m, -135m), new ReconcileGroup("2026-02", 120m, 75m, -45m)]);
        record.Checks.Examples.Single(e => e.Name.StartsWith("Dev", StringComparison.Ordinal)).Mismatches
            .Should().BeEquivalentTo([new ExampleMismatch("people", "*", "a row that loads", "none: the row is error"), new ExampleMismatch("memberships", "*", "a row that loads", "none: the row is held")]);
    }

    [Fact]
    public void A_target_rule_failure_holds_the_whole_member_across_every_table()
    {
        var strict = Inputs.MappingYaml.Replace("assert: \"amount > 0\"", "assert: \"amount > 40\"", StringComparison.Ordinal);

        var run = Run(WithMapping(strict));

        var cleo = run.Result.Targets.Single(t => t.Table == "people").Rows.Single(r => r.Key == "JC0003");
        cleo.Status.Should().Be(Wayfinder.Exchange.Runtime.RowStatus.Held, "Cleo's £30 payment breaks the stricter rule, so none of Cleo loads");
        run.Plan.Records.Should().NotContain(r => r.SourceRow == "members!R4");
    }

    [Fact]
    public void A_wrong_example_says_which_value_differs()
    {
        var wrong = Inputs.OnboardingYaml.Replace("memberships: { grade: Advanced }", "memberships: { grade: Beginner }", StringComparison.Ordinal);

        var example = Run(WithOnboarding(wrong)).Record.Checks.Examples.Single(e => e.Name.StartsWith("Ada", StringComparison.Ordinal));

        example.Mismatches.Should().ContainSingle().Which.Should().Be(new ExampleMismatch("memberships", "grade", "Beginner", "Advanced"));
    }

    [Fact]
    public void A_mapping_that_does_not_fit_reports_every_problem_before_running()
    {
        var broken = Inputs.MappingYaml
            .Replace("from: addresses", "from: postcodes", StringComparison.Ordinal)
            .Replace("first_name:    trim(firstName)", "first_name:    trim(forename)", StringComparison.Ordinal)
            .Replace("person_id: people(memberNo)\n      grade", "person_id: people(memberRef)\n      grade", StringComparison.Ordinal)
            .Replace("on: payments, code", "on: refunds, code", StringComparison.Ordinal);

        FluentActions.Invoking(() => Run(WithMapping(broken))).Should().Throw<InvalidOnboardingException>()
            .Which.Diagnostics.Select(d => d.Code).Should().BeEquivalentTo(["TARGET_FROM_UNKNOWN", "TARGET_NAME_UNKNOWN", "TARGET_REFERENCE_COLUMN_UNKNOWN", "RULE_TARGET_UNKNOWN"]);
    }

    [Fact]
    public void References_that_go_round_in_a_circle_are_refused()
    {
        var cycle = Inputs.MappingYaml.Replace("source_key:    memberNo", "source_key:    memberships(memberNo)", StringComparison.Ordinal);

        FluentActions.Invoking(() => Run(WithMapping(cycle))).Should().Throw<InvalidOnboardingException>()
            .Which.Diagnostics.Select(d => d.Code).Should().Contain("TARGET_REFERENCE_CYCLE");
    }

    [Fact]
    public void An_onboarding_that_does_not_fit_reports_every_problem_before_running()
    {
        var broken = Inputs.OnboardingYaml
            .Replace("  payments: payments.csv\n", "", StringComparison.Ordinal)
            .Replace("file: payments\n    key: R1012\n    column: amount", "file: addresses\n    key: R1012\n    column: amount", StringComparison.Ordinal)
            .Replace("rows: people, expect: 10", "rows: persons, expect: 10", StringComparison.Ordinal);

        FluentActions.Invoking(() => Run(WithOnboarding(broken))).Should().Throw<InvalidOnboardingException>()
            .Which.Diagnostics.Select(d => d.Code).Should().BeEquivalentTo(["ONBOARDING_FILE_MISSING", "OVERRIDE_FILE_UNKEYED", "OVERRIDE_COLUMN_UNKNOWN", "CONTROL_TARGET_UNKNOWN"]);
    }

    [Theory]
    [InlineData("DELETE FROM people")]
    [InlineData("SELECT COUNT(*) FROM people; DROP TABLE people")]
    public void An_after_load_check_must_be_one_query_that_reads(string sql)
    {
        var writing = Inputs.OnboardingYaml.Replace(
            "sql: SELECT COUNT(*) FROM people p WHERE NOT EXISTS (SELECT 1 FROM addresses a WHERE a.person_id = p.id)", $"sql: {sql}", StringComparison.Ordinal);

        FluentActions.Invoking(() => Run(WithOnboarding(writing))).Should().Throw<InvalidOnboardingException>()
            .Which.Diagnostics.Single().Code.Should().Be("AFTER_LOAD_INVALID");
    }

    [Fact]
    public void An_override_follows_its_business_key_into_a_re_sorted_extract()
    {
        var members = Inputs.Files.Single(f => f.Name == "members").Snapshot.Sheets[0];
        var reversed = new RawBatchSnapshot("re-sorted", [members with { Rows = [members.Rows[0], .. members.Rows.Skip(1).Reverse().Select((row, i) => row with { RowNumber = i + 2 })] }]);

        var run = Run(Inputs with { Files = [.. Inputs.Files.Select(f => f.Name == "members" ? new ExtractFile("members", reversed) : f)] });

        run.Record.Passed.Should().BeTrue();
        run.Result.Targets.Single(t => t.Table == "people").Rows.Single(r => r.Key == "JC0004").SourceRow.Should().Be("members!R8");
    }

    [Fact]
    public void An_onboarding_cannot_read_a_file_outside_its_workspace()
    {
        var folder = Directory.CreateTempSubdirectory("exchange-workspace").FullName;
        File.WriteAllText(Path.Combine(folder, "workspace.yaml"), $"title: t\nexchange: {ExchangeVersion.Current}\n");
        File.WriteAllText(Path.Combine(folder, "onboarding.yaml"), "key: o\nversion: 1\nmapping: ../mapping.yaml\n");

        FluentActions.Invoking(() => Wayfinder.Exchange.Onboarding.Workspace.Load(Path.Combine(folder, "onboarding.yaml")))
            .Should().Throw<SourceReadException>().Which.Code.Should().Be("WORKSPACE_PATH_OUTSIDE");
    }

    [Fact]
    public void An_extract_file_cannot_be_outside_the_extract_folder()
    {
        var folder = Directory.CreateTempSubdirectory("exchange-workspace").FullName;
        File.WriteAllText(Path.Combine(folder, "workspace.yaml"), $"title: t\nexchange: {ExchangeVersion.Current}\n");
        File.WriteAllText(Path.Combine(folder, "onboarding.yaml"), "key: o\nversion: 1\nmapping: mapping.yaml\nfiles:\n  members: ../onboarding.yaml\n");

        FluentActions.Invoking(() => Wayfinder.Exchange.Onboarding.Workspace.LoadExtract(Path.Combine(folder, "onboarding.yaml")))
            .Should().Throw<SourceReadException>().Which.Code.Should().Be("EXTRACT_PATH_OUTSIDE");
    }

    [Theory]
    [InlineData("title: t\n", "EXCHANGE_VERSION_MISSING")]
    [InlineData("title: t\nexchange: 0.0.1\n", "EXCHANGE_VERSION_MISMATCH")]
    public void A_workspace_runs_only_on_the_version_of_exchange_it_pins(string workspace, string code)
    {
        var folder = ExampleWorkspace.Copy("exchange-version");
        File.WriteAllText(Path.Combine(folder, "workspace.yaml"), workspace);

        FluentActions.Invoking(() => Wayfinder.Exchange.Onboarding.Workspace.Load(Path.Combine(folder, ExampleWorkspace.Onboarding)))
            .Should().Throw<SourceReadException>().Which.Code.Should().Be(code);
        FluentActions.Invoking(() => Wayfinder.Exchange.Onboarding.Workspace.LoadExtract(Path.Combine(folder, ExampleWorkspace.Onboarding)))
            .Should().Throw<SourceReadException>().Which.Code.Should().Be(code);
    }

    [Fact]
    public void A_run_record_names_the_version_of_exchange_that_ran_it()
    {
        Run().Record.Exchange.Should().Be(ExchangeVersion.Current).And.MatchRegex(@"^\d+\.\d+\.\d+$");
    }
}

using AwesomeAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.SqlServer;
using Wayfinder.Exchange.Tests.Support;
using static Wayfinder.Exchange.Tests.SqlServer.SqlServerContainer;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>
/// Steps 3 and 4 of the target-shaped design, against a real SQL Server: the mapping is checked against the
/// new system's schema and every value against its column, a dry run stages and checks the load and leaves
/// nothing, a load commits the juggling club once and only when everything holds, and an after-load query can
/// read what the load wrote but never change it.
/// </summary>
[Collection(SqlServerGroup.Name)]
public class OnboardingLoadTests(SqlServerContainer sql)
{
    private static readonly string Workspace = Path.Combine("examples", "juggling-club");
    private static readonly string OnboardingFile = Path.Combine(Workspace, "onboardings", "juggling-club", "onboarding.yaml");
    private static readonly string Schema = File.ReadAllText(Path.Combine(Workspace, "new-system", "schema.sql"));
    private static readonly OnboardingInputs Inputs = Wayfinder.Exchange.Onboarding.Workspace.Load(OnboardingFile);
    private static readonly DateTimeOffset At = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private sealed record Attempt(OnboardingRun Run, TargetOutcome Outcome);

    private static Attempt Apply(string db, bool load, OnboardingInputs? inputs = null)
    {
        inputs ??= Inputs;
        var schema = OnboardingLoad.ReadSchema(db, WorkspaceYaml.Deserialize<OnboardingMapping>(inputs.MappingYaml, "mapping"));
        var run = OnboardingRunner.Run(inputs, TimeProvider.System, schema: schema);
        return new Attempt(run, OnboardingLoad.Apply(run, db, load, At));
    }

    private static int Count(string db, string table) => Scalar<int>(db, $"SELECT COUNT(*) FROM {table}");

    [Fact]
    public void A_dry_run_stages_and_checks_the_whole_load_and_leaves_the_database_as_it_was()
    {
        var db = sql.NewDatabase(Schema);

        var (run, outcome) = Apply(db, load: false);

        run.Record.Passed.Should().BeTrue();
        outcome.Changes.Select(c => (c.RecordSet, c.Inserts)).Should().Equal(("people", 10), ("memberships", 10), ("addresses", 10), ("payments", 12));
        outcome.AfterLoad.Should().ContainSingle().Which.Passed.Should().BeTrue();
        outcome.Loaded.Should().BeFalse();
        Count(db, "people").Should().Be(0);
    }

    [Fact]
    public void A_load_writes_every_table_with_each_row_pointing_at_its_person_and_audits_it()
    {
        var db = sql.NewDatabase(Schema);

        var outcome = Apply(db, load: true).Outcome;

        outcome.Loaded.Should().BeTrue();
        (Count(db, "people"), Count(db, "memberships"), Count(db, "addresses"), Count(db, "payments")).Should().Be((10, 10, 10, 12));
        Scalar<string>(db, "SELECT m.grade FROM memberships m JOIN people p ON p.id = m.person_id WHERE p.member_number = 'JC0004'").Should().Be("Advanced");
        Scalar<DateTime>(db, "SELECT date_of_birth FROM people WHERE member_number = 'JC0004'").Should().Be(new DateTime(1987, 2, 14));
        Scalar<int>(db, "SELECT COUNT(*) FROM people WHERE created_at IS NOT NULL").Should().Be(10, "the database fills its own defaults");
        Count(db, "exchange.row_lineage").Should().Be(42);
        Scalar<string>(db, "SELECT run_record FROM exchange.batch").Should().Contain($"\"exchange\": \"{ExchangeVersion.Current}\"").And.Contain("\"extractHash\"");
    }

    [Fact]
    public void Loading_the_same_onboarding_again_changes_nothing()
    {
        var db = sql.NewDatabase(Schema);
        var first = Apply(db, load: true).Outcome;

        var again = Apply(db, load: true).Outcome;

        again.BatchId.Should().Be(first.BatchId);
        again.Changes.Should().OnlyContain(c => c.Inserts == 0 && c.Updates == 0);
        (Count(db, "people"), Count(db, "exchange.batch"), Count(db, "exchange.row_lineage")).Should().Be((10, 1, 42));
    }

    [Fact]
    public void Ids_the_database_generates_are_looked_up_at_load_by_the_referenced_rows_key()
    {
        var generated = Schema.Replace("id            uniqueidentifier NOT NULL PRIMARY KEY", "id            int IDENTITY PRIMARY KEY", StringComparison.Ordinal)
            .Replace("person_id uniqueidentifier", "person_id int", StringComparison.Ordinal).Replace("person_id      uniqueidentifier", "person_id      int", StringComparison.Ordinal);
        var db = sql.NewDatabase(generated);
        var mapping = Inputs.MappingYaml.Replace("id: { column: id, allocate: guid }", "id: { column: id, generated: true }", StringComparison.Ordinal);

        var outcome = Apply(db, load: true, Inputs with { MappingYaml = mapping }).Outcome;

        outcome.Loaded.Should().BeTrue(string.Join(" ", outcome.Problems.Select(p => p.Message)));
        Scalar<string>(db, "SELECT p.member_number FROM payments x JOIN people p ON p.id = x.person_id WHERE x.receipt_number = 'R1012'").Should().Be("JC0002");
    }

    [Fact]
    public void A_mapping_that_does_not_fit_the_new_systems_schema_is_refused_before_anything_runs()
    {
        var different = Schema.Replace("phone         nvarchar(30)     NULL", "phone         nvarchar(30)     NOT NULL", StringComparison.Ordinal)
            .Replace(",\n    method         nvarchar(20)     NOT NULL)", ")", StringComparison.Ordinal)
            .Replace("id            uniqueidentifier NOT NULL PRIMARY KEY", "id            int IDENTITY PRIMARY KEY", StringComparison.Ordinal)
            .Replace("person_id uniqueidentifier", "person_id int", StringComparison.Ordinal).Replace("person_id      uniqueidentifier", "person_id      int", StringComparison.Ordinal);
        var db = sql.NewDatabase(different);

        FluentActions.Invoking(() => Apply(db, load: false)).Should().Throw<InvalidOnboardingException>()
            .Which.Diagnostics.Select(d => d.Code).Distinct().Should().BeEquivalentTo(["TARGET_REQUIRED_COLUMN_UNFILLED", "TARGET_COLUMN_NOT_IN_SCHEMA", "TARGET_ID_MISMATCH"]);
    }

    [Fact]
    public void A_value_too_long_for_its_column_holds_its_member_and_nothing_loads()
    {
        var db = sql.NewDatabase(Schema.Replace("first_name    nvarchar(50)", "first_name    nvarchar(4)", StringComparison.Ordinal));

        var (run, outcome) = Apply(db, load: true);

        run.Record.IssuesByCode.Should().ContainKey("TARGET_VALUE_TOO_LONG").WhoseValue.Should().Be(1, "only Jonah is longer than four letters");
        run.Record.Checks.Controls[0].Difference.Should().Be(-1);
        outcome.Loaded.Should().BeFalse();
        Count(db, "people").Should().Be(0);
    }

    [Fact]
    public void A_failing_after_load_check_stops_the_load()
    {
        var db = sql.NewDatabase(Schema);
        var strict = Inputs.OnboardingYaml.Replace("expect: 0", "expect: 1", StringComparison.Ordinal);

        var outcome = Apply(db, load: true, Inputs with { OnboardingYaml = strict }).Outcome;

        outcome.AfterLoad.Single().Should().Be(new AfterLoadOutcome("Every person has an address", 1, 0, false));
        outcome.Loaded.Should().BeFalse();
        Count(db, "people").Should().Be(0);
    }

    [Fact]
    public void An_after_load_query_can_read_what_the_load_wrote_but_never_change_it()
    {
        var db = sql.NewDatabase(Schema);
        var sneaky = Inputs.OnboardingYaml.Replace("afterLoad:", """
            afterLoad:
              - name: Tries to delete everyone
                sql: WITH everyone AS (SELECT * FROM payments) DELETE FROM everyone
                expect: 0
              - name: Payments are all still there
                sql: SELECT COUNT(*) FROM payments
                expect: 12
            """.TrimEnd() + "\n", StringComparison.Ordinal);

        var outcome = Apply(db, load: false, Inputs with { OnboardingYaml = sneaky }).Outcome;

        outcome.AfterLoad.Single(c => c.Name == "Payments are all still there").Passed.Should().BeTrue("the delete ran inside a savepoint that was rolled back");
    }

    [Fact]
    public void The_cli_loads_the_approved_run_from_committed_files_with_the_connection_string_from_the_environment()
    {
        var db = sql.NewDatabase(Schema);
        var variable = $"EXCHANGE_TEST_TARGET_{Environment.ProcessId}";
        Environment.SetEnvironmentVariable(variable, db);
        var workspace = Git.CommittedExample("exchange-cli-load");
        var onboarding = Path.Combine(workspace, ExampleWorkspace.Onboarding);
        CliApp.Run(["run", onboarding, "--out", Path.Combine(workspace, "runs", "approved")], TextWriter.Null, TextWriter.Null);
        using var stdout = new StringWriter();

        var exit = CliApp.Run(["run", onboarding, "--target-env", variable, "--load", "--expect", Path.Combine(workspace, "runs", "approved", "run.json")], stdout, TextWriter.Null);

        exit.Should().Be(CliApp.Ok, stdout.ToString());
        stdout.ToString().Should().Contain("database people: 10 to insert").And.Contain("after load Every person has an address: holds").And.Contain("loaded as batch juggling-club@");
        Count(db, "payments").Should().Be(12);
    }
}

using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.SqlServer;
using Wayfinder.Exchange.Targets;
using Wayfinder.Exchange.Tests.Support;
using static Wayfinder.Exchange.Tests.SqlServer.SqlServerContainer;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>
/// Phase 4's "done when", against a real SQL Server: the membership example lands in two related tables
/// with its foreign keys looked up, a replay of the same batch changes nothing, a later file updates and
/// removes rows, and a commit the target cannot take writes nothing at all.
/// </summary>
[Collection(SqlServerGroup.Name)]
public class SqlServerTargetTests(SqlServerContainer sql)
{
    private const string Tables = """
        CREATE TABLE dbo.members (id int IDENTITY PRIMARY KEY, member_ref nvarchar(7) NOT NULL UNIQUE, nino char(9) NOT NULL,
            date_of_birth date NOT NULL, joined date NOT NULL, status nvarchar(20) NOT NULL);
        CREATE TABLE dbo.salaries (id int IDENTITY PRIMARY KEY, member_id int NOT NULL REFERENCES dbo.members(id), seq int NOT NULL,
            effective_from date NOT NULL, salary decimal(12,2) NOT NULL, monthly_salary decimal(12,2) NULL, UNIQUE (member_id, seq));
        """;

    private static readonly string Folder = Path.Combine("examples", "membership");
    private static readonly string Yaml = File.ReadAllText(Path.Combine(Folder, "membership.yaml"));
    private static readonly SimulationResult Result =
        BatchSimulator.Simulate(Yaml, XlsxSourceReader.Read(new MemoryStream(ExampleWorkbook.Build(Folder, "Members", "Salaries"))));
    private static readonly CommitPlan Plan = CommitPlan.From(MappingBlueprintYaml.Deserialize(Yaml), Result);

    private static readonly SqlTableBinding Members = new()
    {
        RecordSet = "members",
        Table = "dbo.members",
        KeyColumn = "member_ref",
        Columns = new Dictionary<string, string>
        {
            ["memberRef"] = "member_ref", ["nino"] = "nino", ["dateOfBirth"] = "date_of_birth", ["joined"] = "joined", ["status"] = "status",
        },
    };

    private static readonly SqlTableBinding Salaries = new()
    {
        RecordSet = "salaries",
        Table = "dbo.salaries",
        ParentRecordSet = "members",
        ParentColumn = "member_id",
        SequenceColumn = "seq",
        Columns = new Dictionary<string, string> { ["effectiveFrom"] = "effective_from", ["salary"] = "salary", ["monthlySalary"] = "monthly_salary" },
        ForeignKeys = new Dictionary<string, SqlForeignKey> { ["member_id"] = new("dbo.members", "member_ref", "id") },
    };

    private (SqlServerExchangeTarget Target, string Db) NewTarget()
    {
        var db = sql.NewDatabase(Tables);
        return (new SqlServerExchangeTarget(new SqlServerTargetOptions { ConnectionString = db, Bindings = [Members, Salaries] }), db);
    }

    private static BatchLineage Lineage(string batchId) =>
        new(batchId, Result.BlueprintKey, Result.BlueprintVersion, Result.BlueprintHash, Result.SourceFileHash, new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));

    private static int Count(string db, string table) => Scalar<int>(db, $"SELECT COUNT(*) FROM {table}");

    [Fact]
    public void A_first_commit_inserts_every_record_looks_up_each_salarys_member_and_audits_the_batch()
    {
        var (target, db) = NewTarget();

        var receipt = target.Commit(Plan, Lineage("batch-1"));

        receipt.Diff.RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 3, 0, 0, 0), new RecordSetDiff("salaries", 4, 0, 0, 0)]);
        Scalar<int>(db, "SELECT COUNT(*) FROM dbo.salaries s JOIN dbo.members m ON m.id = s.member_id WHERE m.member_ref = 'M000001'").Should().Be(2);
        Scalar<string>(db, "SELECT source_row FROM exchange.row_lineage WHERE row_key = 'M000003'").Should().Be("Members!R5");
        Count(db, "exchange.row_lineage").Should().Be(7);
        Scalar<string>(db, "SELECT blueprint_key FROM exchange.batch WHERE batch_id = 'batch-1'").Should().Be("membership-return");
    }

    [Fact]
    public void Replaying_the_same_batch_changes_nothing_and_returns_the_first_receipt()
    {
        var (target, db) = NewTarget();
        var first = target.Commit(Plan, Lineage("batch-1"));

        var replay = target.Commit(Plan, Lineage("batch-1"));

        replay.Should().BeEquivalentTo(first);
        (Count(db, "dbo.members"), Count(db, "dbo.salaries"), Count(db, "exchange.row_lineage"), Count(db, "exchange.batch")).Should().Be((3, 4, 7, 1));
        target.Diff(Plan).RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 0, 0, 3, 0), new RecordSetDiff("salaries", 0, 0, 4, 0)]);
    }

    [Fact]
    public void A_batch_id_committed_once_cannot_be_reused_for_different_records()
    {
        var (target, _) = NewTarget();
        target.Commit(Plan, Lineage("batch-1"));
        var different = Plan with { Records = [.. Plan.Records.Skip(1)] };

        target.Invoking(t => t.Commit(different, Lineage("batch-1")))
            .Should().Throw<TargetRejectedException>().Which.Problems.Single().Code.Should().Be("TARGET_BATCH_ALREADY_COMMITTED");
    }

    [Fact]
    public void A_later_file_updates_a_changed_row_keeps_the_rest_and_removes_a_child_it_no_longer_has()
    {
        var (target, db) = NewTarget();
        target.Commit(Plan, Lineage("batch-1"));
        var later = Plan with
        {
            Records = [.. Plan.Records.Where(r => r.Key != "M000001/2").Select(r => r.Key == "M000003/1" ? WithSalary(r, 41000m) : r)],
        };

        target.Diff(later).RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 0, 0, 3, 0), new RecordSetDiff("salaries", 0, 1, 2, 1)]);
        target.Commit(later, Lineage("batch-2"));

        Count(db, "dbo.salaries").Should().Be(3);
        Scalar<decimal>(db, "SELECT s.salary FROM dbo.salaries s JOIN dbo.members m ON m.id = s.member_id WHERE m.member_ref = 'M000003'").Should().Be(41000m);
        Scalar<string>(db, "SELECT change FROM exchange.row_lineage WHERE batch_id = 'batch-2'").Should().Be("U");
    }

    [Fact]
    public void A_salary_for_a_member_the_target_cannot_find_is_a_problem_and_the_whole_commit_writes_nothing()
    {
        var (target, db) = NewTarget();
        var orphan = Plan.Records.First(r => r.RecordSet == "salaries") with { Key = "M999999/1" };
        var plan = Plan with { Records = [.. Plan.Records, orphan] };

        target.Diff(plan).Problems.Should().ContainSingle().Which.Code.Should().Be("TARGET_FOREIGN_KEY_NOT_FOUND");
        target.Invoking(t => t.Commit(plan, Lineage("batch-1"))).Should().Throw<TargetRejectedException>();

        (Count(db, "dbo.members"), Count(db, "dbo.salaries"), Count(db, "exchange.batch")).Should().Be((0, 0, 0));
    }

    [Fact]
    public void A_foreign_key_matches_only_the_exact_text_of_its_key()
    {
        var (target, _) = NewTarget();
        var lowered = Plan.Records.First(r => r.RecordSet == "salaries") with { Key = "m000001/9" };
        var plan = Plan with { Records = [.. Plan.Records, lowered] };

        target.Diff(plan).Problems.Should().ContainSingle().Which.Message.Should().Be("'m000001' in member_id matches no member_ref in dbo.members.");
    }

    [Fact]
    public void Records_staged_a_few_at_a_time_commit_exactly_as_records_staged_at_once()
    {
        var (target, db) = NewTarget();
        var batchSize = StagedRows.BatchSize;
        StagedRows.BatchSize = 2;
        try
        {
            var receipt = target.Commit(Plan, Lineage("batch-1"));

            receipt.Diff.RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 3, 0, 0, 0), new RecordSetDiff("salaries", 4, 0, 0, 0)]);
            (Count(db, "dbo.members"), Count(db, "dbo.salaries"), Count(db, "exchange.row_lineage")).Should().Be((3, 4, 7));
        }
        finally
        {
            StagedRows.BatchSize = batchSize;
        }
    }

    [Fact]
    public void A_plans_hash_taken_a_record_at_a_time_is_the_hash_of_the_whole_plan_at_once()
    {
        var whole = System.Text.Json.JsonSerializer.Serialize(Plan.Records.Select(record => new
        {
            record.RecordSet,
            record.Key,
            Values = new SortedDictionary<string, object?>(record.Values.ToDictionary(), StringComparer.Ordinal),
            record.SourceRow,
            record.Corrections,
        }));

        AuditLog.PlanHash(Plan.Records).Should().Be(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(whole))));
        AuditLog.PlanHash([]).Should().Be(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("[]"u8)));
    }

    [Fact]
    public async Task The_schema_lists_each_bound_tables_columns_and_which_need_a_value()
    {
        var (_, db) = NewTarget();

        var tables = await new SqlServerTargetSchema(new SqlServerTargetOptions { ConnectionString = db, Bindings = [Members, Salaries] }).GetTablesAsync();

        var members = tables.Single(t => t.Name == "dbo.members").Columns;
        members.Single(c => c.Name == "member_ref").Should().Be(new TargetColumn("member_ref", "nvarchar(7)", true));
        members.Single(c => c.Name == "id").Required.Should().BeFalse();
        tables.Single(t => t.Name == "dbo.salaries").Columns.Single(c => c.Name == "salary").Type.Should().Be("decimal(12,2)");
    }

    [Fact]
    public void A_binding_that_cannot_find_its_rows_again_is_refused_up_front()
    {
        var keyless = Members with { KeyColumn = null };

        FluentActions.Invoking(() => new SqlServerExchangeTarget(new SqlServerTargetOptions { ConnectionString = "unused", Bindings = [keyless] }))
            .Should().Throw<ArgumentException>().WithMessage("*members*KeyColumn*");
    }

    private static PlannedRecord WithSalary(PlannedRecord record, decimal salary) =>
        record with { Values = new Dictionary<string, object?>(record.Values) { ["salary"] = salary, ["monthlySalary"] = Math.Round(salary / 12, 2) } };
}

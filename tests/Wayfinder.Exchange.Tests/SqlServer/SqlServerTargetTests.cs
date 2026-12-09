using FluentAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.SqlServer;
using Wayfinder.Exchange.Targets;
using static Wayfinder.Exchange.Tests.SqlServer.SqlServerContainer;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>
/// How a load writes, against a real SQL Server: rows are staged and merged by key with their foreign keys
/// looked up by exact text, a second load of the same batch changes nothing, a later load updates what changed,
/// and a load the database cannot take writes nothing at all.
/// </summary>
[Collection(SqlServerGroup.Name)]
public class SqlServerTargetTests(SqlServerContainer sql)
{
    private const string Tables = """
        CREATE TABLE dbo.members (id int IDENTITY PRIMARY KEY, member_ref nvarchar(7) NOT NULL UNIQUE, status nvarchar(20) NOT NULL);
        CREATE TABLE dbo.salaries (id int IDENTITY PRIMARY KEY, ref nvarchar(10) NOT NULL UNIQUE, member_id int NOT NULL REFERENCES dbo.members(id),
            salary decimal(12,2) NOT NULL);
        """;

    private static readonly SqlTableBinding Members = new()
    {
        RecordSet = "members",
        Table = "dbo.members",
        KeyColumn = "member_ref",
        Columns = new Dictionary<string, string> { ["member_ref"] = "member_ref", ["status"] = "status" },
    };

    private static readonly SqlTableBinding Salaries = new()
    {
        RecordSet = "salaries",
        Table = "dbo.salaries",
        KeyColumn = "ref",
        Columns = new Dictionary<string, string> { ["ref"] = "ref", ["member_id"] = "member_id", ["salary"] = "salary" },
        ForeignKeys = new Dictionary<string, SqlForeignKey> { ["member_id"] = new("dbo.members", "member_ref", "id") },
    };

    private static readonly CommitPlan Plan = new(
    [
        Row("members", 2, ("member_ref", "M000001"), ("status", "Active")),
        Row("members", 3, ("member_ref", "M000002"), ("status", "Deferred")),
        Row("members", 4, ("member_ref", "M000003"), ("status", "Active")),
        Row("salaries", 2, ("ref", "S1"), ("member_id", "M000001"), ("salary", 30000m)),
        Row("salaries", 3, ("ref", "S2"), ("member_id", "M000001"), ("salary", 31000m)),
        Row("salaries", 4, ("ref", "S3"), ("member_id", "M000002"), ("salary", 25000m)),
        Row("salaries", 5, ("ref", "S4"), ("member_id", "M000003"), ("salary", 40000m)),
    ], HeldAggregates: 0);

    /// <summary>A record of a table, keyed by its first value, from the given row of its file.</summary>
    private static PlannedRecord Row(string table, int row, params (string Column, object? Value)[] values) =>
        new(table, (string)values[0].Value!, values.ToDictionary(v => v.Column, v => v.Value), $"{table}!R{row}", []);

    private static CommitPlan With(params PlannedRecord[] records) =>
        Plan with { Records = [.. Plan.Records.Where(r => !records.Any(changed => changed.Key == r.Key)), .. records] };

    private (SqlServerExchangeTarget Target, string Db) NewTarget()
    {
        var db = sql.NewDatabase(Tables);
        return (new SqlServerExchangeTarget(new SqlServerTargetOptions { ConnectionString = db, Bindings = [Members, Salaries] }), db);
    }

    private static BatchLineage Lineage(string batchId) =>
        new(batchId, new UsedFile("scheme-to-new-system", 1, "mapping-hash"), "extract-hash", new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));

    /// <summary>Writes the plan, committing under the lineage when there is one and the database found no problem.</summary>
    private static (TargetDiff Diff, CommitReceipt? Receipt) Load(SqlServerExchangeTarget target, CommitPlan plan, string? batchId)
    {
        var (diff, receipt, _) = target.Apply(
            new PlanToWrite(plan.Stream(), () => AuditLog.PlanHash(plan.Records)),
            batchId is null ? null : Lineage(batchId),
            (_, _) => 0,
            (written, _) => written.Problems.Count == 0);
        return (diff, receipt);
    }

    private static int Count(string db, string table) => Scalar<int>(db, $"SELECT COUNT(*) FROM {table}");

    [Fact]
    public void A_first_load_inserts_every_record_looks_up_each_salarys_member_and_audits_the_batch()
    {
        var (target, db) = NewTarget();

        var receipt = Load(target, Plan, "batch-1").Receipt!;

        receipt.Diff.RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 3, 0, 0), new RecordSetDiff("salaries", 4, 0, 0)]);
        Scalar<int>(db, "SELECT COUNT(*) FROM dbo.salaries s JOIN dbo.members m ON m.id = s.member_id WHERE m.member_ref = 'M000001'").Should().Be(2);
        Scalar<string>(db, "SELECT source_row FROM exchange.row_lineage WHERE row_key = 'M000003'").Should().Be("members!R4");
        Count(db, "exchange.row_lineage").Should().Be(7);
        Scalar<string>(db, "SELECT blueprint_key FROM exchange.batch WHERE batch_id = 'batch-1'").Should().Be("scheme-to-new-system");
    }

    [Fact]
    public void Loading_the_same_batch_again_changes_nothing_and_returns_the_first_receipt()
    {
        var (target, db) = NewTarget();
        var first = Load(target, Plan, "batch-1").Receipt;

        var again = Load(target, Plan, "batch-1").Receipt;

        again.Should().BeEquivalentTo(first);
        (Count(db, "dbo.members"), Count(db, "dbo.salaries"), Count(db, "exchange.row_lineage"), Count(db, "exchange.batch")).Should().Be((3, 4, 7, 1));
        Load(target, Plan, null).Diff.RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 0, 0, 3), new RecordSetDiff("salaries", 0, 0, 4)]);
    }

    [Fact]
    public void A_batch_id_loaded_once_cannot_be_reused_for_different_records()
    {
        var (target, _) = NewTarget();
        Load(target, Plan, "batch-1");
        var different = Plan with { Records = [.. Plan.Records.Take(6)] };

        FluentActions.Invoking(() => Load(target, different, "batch-1"))
            .Should().Throw<TargetRejectedException>().Which.Problems.Single().Code.Should().Be("TARGET_BATCH_ALREADY_COMMITTED");
    }

    [Fact]
    public void A_later_load_updates_a_changed_row_and_keeps_the_rest()
    {
        var (target, db) = NewTarget();
        Load(target, Plan, "batch-1");
        var later = With(Row("salaries", 5, ("ref", "S4"), ("member_id", "M000003"), ("salary", 41000m)));

        var receipt = Load(target, later, "batch-2").Receipt!;

        receipt.Diff.RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 0, 0, 3), new RecordSetDiff("salaries", 0, 1, 3)]);
        Scalar<decimal>(db, "SELECT salary FROM dbo.salaries WHERE ref = 'S4'").Should().Be(41000m);
        Scalar<string>(db, "SELECT change FROM exchange.row_lineage WHERE batch_id = 'batch-2'").Should().Be("U");
    }

    [Fact]
    public void A_salary_for_a_member_the_database_cannot_find_is_a_problem_and_the_whole_load_writes_nothing()
    {
        var (target, db) = NewTarget();
        var plan = With(Row("salaries", 6, ("ref", "S9"), ("member_id", "M999999"), ("salary", 1m)));

        var (diff, receipt) = Load(target, plan, "batch-1");

        diff.Problems.Should().ContainSingle().Which.Code.Should().Be("TARGET_FOREIGN_KEY_NOT_FOUND");
        receipt.Should().BeNull();
        (Count(db, "dbo.members"), Count(db, "dbo.salaries"), Count(db, "exchange.batch")).Should().Be((0, 0, 0));
    }

    [Fact]
    public void A_foreign_key_matches_only_the_exact_text_of_its_key()
    {
        var (target, _) = NewTarget();
        var plan = With(Row("salaries", 6, ("ref", "S9"), ("member_id", "m000001"), ("salary", 1m)));

        Load(target, plan, null).Diff.Problems.Should().ContainSingle().Which.Message.Should().Be("'m000001' in member_id matches no member_ref in dbo.members.");
    }

    [Fact]
    public void Records_staged_a_few_at_a_time_load_exactly_as_records_staged_at_once()
    {
        var (target, db) = NewTarget();
        var batchSize = StagedRows.BatchSize;
        StagedRows.BatchSize = 2;
        try
        {
            var receipt = Load(target, Plan, "batch-1").Receipt!;

            receipt.Diff.RecordSets.Should().BeEquivalentTo([new RecordSetDiff("members", 3, 0, 0), new RecordSetDiff("salaries", 4, 0, 0)]);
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
    public async Task The_schema_lists_each_tables_columns_and_which_need_a_value()
    {
        var (_, db) = NewTarget();

        var tables = await new SqlServerTargetSchema(db, ["dbo.members", "dbo.salaries"]).GetTablesAsync();

        var members = tables.Single(t => t.Name == "dbo.members").Columns;
        members.Single(c => c.Name == "member_ref").Should().Be(new TargetColumn("member_ref", "nvarchar(7)", true));
        members.Single(c => c.Name == "id").Required.Should().BeFalse();
        tables.Single(t => t.Name == "dbo.salaries").Columns.Single(c => c.Name == "salary").Type.Should().Be("decimal(12,2)");
    }
}

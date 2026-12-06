using FluentAssertions;
using Wayfinder.Exchange.SqlServer;
using Wayfinder.Exchange.Targets;
using static Wayfinder.Exchange.Tests.SqlServer.SqlServerContainer;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>An effective-dated table keeps every version: a change closes the current one and adds the next, never rewriting history.</summary>
[Collection(SqlServerGroup.Name)]
public class EffectiveDatingTests(SqlServerContainer sql)
{
    private static readonly SqlTableBinding Rates = new()
    {
        RecordSet = "rates",
        Table = "dbo.rates",
        KeyColumn = "code",
        Columns = new Dictionary<string, string> { ["code"] = "code", ["rate"] = "rate", ["from"] = "valid_from" },
        EffectiveFromColumn = "valid_from",
        EffectiveToColumn = "valid_to",
    };

    private static CommitPlan Plan(string from, decimal rate) =>
        new([new PlannedRecord("rates", "STD", new Dictionary<string, object?> { ["code"] = "STD", ["rate"] = rate, ["from"] = DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture) }, "Rates!R2", [])], 0);

    private static BatchLineage Lineage(string id) => new(id, "rates", 1, "h", "f", DateTimeOffset.UnixEpoch);

    private (SqlServerExchangeTarget Target, string Db) NewTarget()
    {
        var db = sql.NewDatabase("CREATE TABLE dbo.rates (code nvarchar(10) NOT NULL, rate decimal(5,2) NOT NULL, valid_from date NOT NULL, valid_to date NULL);");
        return (new SqlServerExchangeTarget(new SqlServerTargetOptions { ConnectionString = db, Bindings = [Rates] }), db);
    }

    [Fact]
    public void A_change_closes_the_current_version_and_adds_the_new_one()
    {
        var (target, db) = NewTarget();
        target.Commit(Plan("2026-01-01", 5m), Lineage("b1"));

        var receipt = target.Commit(Plan("2026-04-01", 6m), Lineage("b2"));

        receipt.Diff.RecordSets.Single().Updates.Should().Be(1);
        Scalar<int>(db, "SELECT COUNT(*) FROM dbo.rates").Should().Be(2);
        Scalar<DateTime>(db, "SELECT valid_to FROM dbo.rates WHERE rate = 5").Should().Be(new DateTime(2026, 4, 1));
        Scalar<decimal>(db, "SELECT rate FROM dbo.rates WHERE valid_to IS NULL").Should().Be(6m);
    }

    [Fact]
    public void The_same_values_from_a_later_date_are_not_a_new_version()
    {
        var (target, db) = NewTarget();
        target.Commit(Plan("2026-01-01", 5m), Lineage("b1"));

        target.Commit(Plan("2026-06-01", 5m), Lineage("b2")).Diff.RecordSets.Single().Unchanged.Should().Be(1);
        Scalar<int>(db, "SELECT COUNT(*) FROM dbo.rates").Should().Be(1);
    }

    [Fact]
    public void A_change_dated_on_or_before_the_current_version_is_refused()
    {
        var (target, db) = NewTarget();
        target.Commit(Plan("2026-04-01", 6m), Lineage("b1"));

        target.Diff(Plan("2026-02-01", 7m)).Problems.Should().ContainSingle().Which.Code.Should().Be("TARGET_BACKDATED_CHANGE");
        target.Invoking(t => t.Commit(Plan("2026-02-01", 7m), Lineage("b2"))).Should().Throw<TargetRejectedException>();
        Scalar<int>(db, "SELECT COUNT(*) FROM dbo.rates").Should().Be(1);
    }
}

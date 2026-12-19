using AwesomeAssertions;
using Wayfinder.Exchange.Workbench;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>
/// With the new system's database, a mapping that misses a column the database requires still opens in the
/// workbench, with the problem listed, so the column can be added there.
/// </summary>
[Collection(SqlServerGroup.Name)]
public class WorkbenchSchemaTests(SqlServerContainer sql)
{
    [Fact]
    public void A_required_column_nothing_fills_is_listed_and_can_be_added_in_the_workbench()
    {
        var workspace = ExampleWorkspace.Copy("exchange-workbench-schema");
        var schema = File.ReadAllText(Path.Combine(workspace, "new-system", "schema.sql"))
            .Replace("phone         nvarchar(30)     NULL", "phone         nvarchar(30)     NOT NULL", StringComparison.Ordinal);
        var session = new WorkbenchSession(new WorkbenchSettings(Path.Combine(workspace, "onboardings", "juggling-club", "onboarding.yaml"), 0, sql.NewDatabase(schema)), TimeProvider.System);

        var before = session.View();

        before.Tables.Should().HaveCount(4);
        before.Onboarding.Passed.Should().BeFalse();
        before.Problems.Should().ContainSingle().Which.Code.Should().Be("TARGET_REQUIRED_COLUMN_UNFILLED");
        before.Tables.Single(t => t.Table == "people").UnfilledRequired.Should().Equal("phone");

        var (after, problems) = session.AddColumn(new TargetColumn("people", "phone"), "'unknown'");

        problems.Should().BeEmpty();
        after!.Problems.Should().BeEmpty();
        after.Onboarding.Passed.Should().BeTrue();
    }

    [Fact]
    public void Adding_a_column_offers_every_column_of_the_new_system_the_mapping_does_not_fill_required_first()
    {
        var workspace = ExampleWorkspace.Copy("exchange-workbench-unfilled");
        var schema = File.ReadAllText(Path.Combine(workspace, "new-system", "schema.sql"))
            .Replace("created_at    datetime2        NOT NULL DEFAULT SYSUTCDATETIME());", "created_at    datetime2        NOT NULL DEFAULT SYSUTCDATETIME(),\n    row_no        int              IDENTITY(1,1) NOT NULL,\n    nickname      nvarchar(40)     NOT NULL);", StringComparison.Ordinal);
        var session = new WorkbenchSession(new WorkbenchSettings(Path.Combine(workspace, "onboardings", "juggling-club", "onboarding.yaml"), 0, sql.NewDatabase(schema)), TimeProvider.System);

        var people = session.View().Tables.Single(t => t.Table == "people");

        people.Unfilled.Should().Equal(
            new UnfilledColumn("nickname", "nvarchar(40)", Required: true),
            new UnfilledColumn("phone", "nvarchar(30)", Required: false),
            new UnfilledColumn("created_at", "datetime2", Required: false));
    }
}

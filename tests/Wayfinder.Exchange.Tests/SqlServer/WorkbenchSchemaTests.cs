using FluentAssertions;
using Wayfinder.Exchange.Workbench;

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
        var workspace = CopyWorkspace();
        var schema = File.ReadAllText(Path.Combine(workspace, "new-system", "schema.sql"))
            .Replace("phone         nvarchar(30)     NULL", "phone         nvarchar(30)     NOT NULL", StringComparison.Ordinal);
        var session = new WorkbenchSession(Path.Combine(workspace, "onboardings", "juggling-club", "onboarding.yaml"), sql.NewDatabase(schema), TimeProvider.System);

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

    private static string CopyWorkspace()
    {
        var source = Path.Combine("examples", "juggling-club");
        var target = Directory.CreateTempSubdirectory("exchange-workbench-schema").FullName;
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return target;
    }
}

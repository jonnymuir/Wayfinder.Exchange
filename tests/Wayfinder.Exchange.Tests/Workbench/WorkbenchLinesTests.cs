using AwesomeAssertions;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>Each table and column the canvas shows says its line in its file, so the page can go from one to the other.</summary>
public sealed class WorkbenchLinesTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-lines");

    private WorkbenchView View() => new WorkbenchSession(new WorkbenchSettings(Path.Combine(_workspace, ExampleWorkspace.Onboarding), 0), TimeProvider.System).View();

    [Fact]
    public void A_table_and_its_columns_say_their_lines_in_the_mapping()
    {
        var people = View().Tables.Single(t => t.Table == "people");

        people.Line.Should().Be(6);
        people.Columns.Single(c => c.Name == "first_name").Line.Should().Be(13);
    }

    [Fact]
    public void A_source_column_says_its_line_in_the_source_profile()
    {
        View().Sources.Single(s => s.File == "members").Columns.Single(c => c.Name == "surname").Line.Should().Be(10);
    }

    [Fact]
    public void A_line_moves_with_the_text()
    {
        var mapping = Path.Combine(_workspace, "incumbents", "oldclub", "mapping.yaml");
        File.WriteAllText(mapping, "# reviewed with the club\n" + File.ReadAllText(mapping));

        View().Tables.Single(t => t.Table == "people").Columns.Single(c => c.Name == "first_name").Line.Should().Be(14);
    }
}

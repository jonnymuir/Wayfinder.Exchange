using AwesomeAssertions;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// How a source column is read can be changed in the workbench: the column's line in the source profile is rewritten
/// and nothing else, and only when the onboarding still fits.
/// </summary>
public sealed class WorkbenchSourceColumnTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-source-column");

    private string SourceFile => Path.Combine(_workspace, "incumbents", "oldclub", "source.yaml");

    private WorkbenchSession Session() => new(new WorkbenchSettings(Path.Combine(_workspace, ExampleWorkspace.Onboarding), 0), TimeProvider.System);

    private static SourceColumnEdit Edit(string header) => new(header, "Text", null, null, null, Required: true);

    [Fact]
    public void The_view_says_how_each_source_column_is_read()
    {
        var members = Session().View().Sources.Single(s => s.File == "members").Columns;

        members.Single(c => c.Name == "dateOfBirth").Formats.Should().Equal("dd/MM/yyyy");
        members.Single(c => c.Name == "memberNo").Pattern.Should().Be("^JC[0-9]{4}$");
        members.Single(c => c.Name == "email").Required.Should().BeFalse();
    }

    [Fact]
    public void A_change_rewrites_that_column_on_its_line_and_runs_again()
    {
        var before = File.ReadAllText(SourceFile);

        var (view, problems) = Session().SetSourceColumn("members", "surname", Edit("Surname") with { Required = false });

        problems.Should().BeEmpty();
        File.ReadAllText(SourceFile).Should().Be(before.Replace("surname:     { header: Surname }", "surname:     { header: Surname, required: false }", StringComparison.Ordinal));
        view!.Sources.Single(s => s.File == "members").Columns.Single(c => c.Name == "surname").Required.Should().BeFalse();
    }

    [Fact]
    public void Every_setting_is_written_and_only_what_differs_from_the_defaults()
    {
        var before = File.ReadAllText(SourceFile);

        Session().SetSourceColumn("payments", "paidOn", Edit("Paid On") with { Type = "Date", Formats = ["yyyy-MM-dd", " d/M/yyyy ", ""], Pattern = "^[0-9]" }).Problems.Should().BeEmpty();

        File.ReadAllText(SourceFile).Should().Be(before.Replace(
            "paidOn:    { header: Paid On, type: Date, formats: [yyyy-MM-dd] }",
            "paidOn:    { header: Paid On, type: Date, formats: [yyyy-MM-dd, d/M/yyyy], pattern: \"^[0-9]\" }",
            StringComparison.Ordinal));
    }

    public static TheoryData<string, SourceColumnEdit, string> Refused => new()
    {
        { "grade", Edit("Grade") with { Lookup = "nosuch" }, "nosuch" },
        { "grade", Edit("Grade") with { Type = "Colour" }, "SOURCE_COLUMN_REFUSED" },
        { "grade", Edit(" "), "SOURCE_COLUMN_REFUSED" },
        { "phone", Edit("Phone"), "SOURCE_COLUMN_NOT_FOUND" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_change_that_does_not_fit_is_refused_and_nothing_is_written(string column, SourceColumnEdit edit, string why)
    {
        var before = File.ReadAllText(SourceFile);

        var (view, problems) = Session().SetSourceColumn("members", column, edit);

        view.Should().BeNull();
        problems.Should().Contain(p => p.Code.Contains(why, StringComparison.Ordinal) || p.Message.Contains(why, StringComparison.Ordinal));
        File.ReadAllText(SourceFile).Should().Be(before);
    }
}

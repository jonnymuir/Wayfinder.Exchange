using AwesomeAssertions;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// The Extract view profiles the extract with its values as they are, since the workbench runs on the operator's
/// machine, and suggests how its files join, marking the joins the source profile already declares.
/// </summary>
public sealed class WorkbenchExtractTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-extract");

    private string SourceFile => Path.Combine(_workspace, "incumbents", "oldclub", "source.yaml");

    private WorkbenchSession Session() => new(new WorkbenchSettings(Path.Combine(_workspace, ExampleWorkspace.Onboarding), 0), TimeProvider.System);

    [Fact]
    public void Each_file_is_profiled_with_its_values_as_they_are()
    {
        var (extract, problems) = Session().Extract();

        problems.Should().BeEmpty();
        extract!.Files.Select(f => f.Name).Should().Equal("addresses", "members", "payments");
        var surname = extract.Files.Single(f => f.Name == "members").Profile.Columns.Single(c => c.Header == "Surname");
        surname.Samples.Should().Contain("Fenwick");
        surname.Filled.Should().Be(10);
    }

    [Fact]
    public void A_join_the_source_profile_declares_is_marked_as_declared()
    {
        var joins = Session().Extract().Extract!.Joins;

        joins.Should().ContainEquivalentOf(new JoinView("addresses", "Member No", "members", "Member No", 10, 10, Declared: true));
        joins.Should().Contain(j => j.File == "payments" && j.KeyFile == "members" && j.Declared);
    }

    [Fact]
    public void A_suggestion_the_source_profile_already_settles_another_way_is_left_out()
    {
        var joins = Session().Extract().Extract!.Joins;

        joins.Should().OnlyContain(j => j.Declared, "members and addresses are one to one, so each looks like the other's parent, but addresses belongs to members");
        joins.Should().NotContain(j => j.File == "members");
    }

    [Fact]
    public void A_join_the_source_profile_does_not_declare_is_suggested_but_not_marked()
    {
        File.WriteAllText(SourceFile, File.ReadAllText(SourceFile).Replace("    belongsTo: { members: memberNo }\n    columns:\n      receiptNo", "    columns:\n      receiptNo", StringComparison.Ordinal));

        var joins = Session().Extract().Extract!.Joins;

        joins.Single(j => j.File == "payments" && j.KeyFile == "members").Declared.Should().BeFalse();
        joins.Single(j => j.File == "addresses" && j.KeyFile == "members").Declared.Should().BeTrue();
    }

    [Fact]
    public void A_file_declared_to_belong_through_another_column_does_not_mark_the_suggested_join()
    {
        File.WriteAllText(SourceFile, File.ReadAllText(SourceFile).Replace("    belongsTo: { members: memberNo }\n    columns:\n      receiptNo", "    belongsTo: { members: receiptNo }\n    columns:\n      receiptNo", StringComparison.Ordinal));

        Session().Extract().Extract!.Joins.Single(j => j.File == "payments" && j.KeyFile == "members").Declared.Should().BeFalse();
    }

    [Fact]
    public void An_extract_that_cannot_be_read_says_why()
    {
        File.Delete(Path.Combine(_workspace, "onboardings", "juggling-club", "extract", "members.csv"));

        var (extract, problems) = Session().Extract();

        extract.Should().BeNull();
        problems.Should().ContainSingle().Which.Message.Should().Contain("members.csv");
    }
}

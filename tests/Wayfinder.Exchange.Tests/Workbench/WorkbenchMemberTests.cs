using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>One member, found by business key, in every file and table; and a worked example made from what they load as.</summary>
public sealed class WorkbenchMemberTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-member");

    private string OnboardingFile => Path.Combine(_workspace, ExampleWorkspace.Onboarding);

    private WorkbenchSession Session() => new(new WorkbenchSettings(OnboardingFile, 0), TimeProvider.System);

    [Fact]
    public void A_member_shows_their_rows_in_every_file_and_table_with_the_overrides_applied_and_what_each_value_read()
    {
        var member = Session().Member("JC0004")!;

        (member.File, member.Status, member.CannotMakeExample).Should().Be(("members", "Clean", null));
        member.Sources.Select(s => (s.File, s.Rows.Count)).Should().Equal(("members", 1), ("addresses", 1), ("payments", 1));
        member.Sources[0].Rows[0].Overrides.Should().Equal("dateOfBirth, decided by data.officer");
        member.Tables.Select(t => t.Table).Should().Equal("people", "memberships", "addresses", "payments");
        var person = member.Tables[0].Rows.Single();
        person.Values["date_of_birth"].Should().Be("1987-02-14");
        person.Inputs["date_of_birth"]["dateOfBirth"].Should().Be("1987-02-14");
    }

    [Theory]
    [InlineData("JC9999")]
    [InlineData("R1001")]
    public void Only_a_member_the_extract_has_is_found_by_the_key_of_a_file_that_belongs_to_nothing(string key)
    {
        Session().Member(key).Should().BeNull();
    }

    [Fact]
    public void A_worked_example_made_from_a_member_holds_every_value_they_load_as_and_the_rest_of_the_file_is_left_alone()
    {
        var before = File.ReadAllText(OnboardingFile);

        var (view, problems) = Session().MakeExample("JC0003", "Cleo loads as she is");

        problems.Should().BeEmpty();
        var after = File.ReadAllText(OnboardingFile);
        var start = after.IndexOf("  - name: Cleo loads as she is", StringComparison.Ordinal);
        after.Remove(start, after.IndexOf("afterLoad:", StringComparison.Ordinal) - start).Should().Be(before);
        var example = WorkspaceYaml.Deserialize<OnboardingDefinition>(after, "onboarding").Examples[^1];
        example.Source.Should().Equal(new Dictionary<string, string> { ["members"] = "JC0003" });
        example.Expect.Keys.Should().Equal("people", "memberships");
        example.Expect["people"].Should().Contain("first_name", "Cleo").And.Contain("club_id", "42");
        example.Expect["memberships"].Should().NotContainKey("person_id", "a reference to another table's row is left out");
        view!.Checks!.Examples.Single(e => e.Name == "Cleo loads as she is").Passed.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "EXAMPLE_NAME_MISSING")]
    [InlineData("Ada's grade code becomes its name", "EXAMPLE_EXISTS")]
    public void An_example_needs_a_name_of_its_own(string name, string code)
    {
        var before = File.ReadAllText(OnboardingFile);

        Session().MakeExample("JC0003", name).Problems.Should().ContainSingle().Which.Code.Should().Be(code);

        File.ReadAllText(OnboardingFile).Should().Be(before);
    }

    [Fact]
    public void A_member_who_does_not_load_cannot_be_a_worked_example()
    {
        var yaml = File.ReadAllText(OnboardingFile);
        File.WriteAllText(OnboardingFile, yaml[..yaml.IndexOf("overrides:", StringComparison.Ordinal)] + yaml[yaml.IndexOf("controls:", StringComparison.Ordinal)..]);

        Session().Member("JC0002")!.CannotMakeExample.Should().NotBeNull("payment R1012 holds JC0002");
        Session().MakeExample("JC0002", "Bram").Problems.Should().ContainSingle().Which.Code.Should().Be("EXAMPLE_REFUSED");
    }
}

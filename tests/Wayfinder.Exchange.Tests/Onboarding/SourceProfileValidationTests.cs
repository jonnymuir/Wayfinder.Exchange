using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>A source profile is checked before anything is read: every problem at once, each with a stable code.</summary>
public class SourceProfileValidationTests
{
    private const string Valid = """
        key: scheme
        version: 1
        files:
          members:
            key: memberRef
            columns:
              memberRef: { header: Member Ref }
              salary:    { header: Salary, type: Decimal }
          salaries:
            belongsTo: { members: memberRef }
            columns:
              memberRef: { header: Member Ref }
              amount:    { header: Amount, type: Decimal }
        """;

    private static IEnumerable<string> CodesFor(string yaml) =>
        MappingBlueprintValidator.Validate(SourceCompiler.Compile(WorkspaceYaml.Deserialize<SourceProfile>(yaml, "source profile"))).Select(d => d.Code);

    [Fact]
    public void A_well_formed_profile_has_no_diagnostics()
    {
        CodesFor(Valid).Should().BeEmpty();
    }

    [Theory]
    [InlineData("key: memberRef", "key: nope", "UNKNOWN_ROW_KEY")]
    [InlineData("belongsTo: { members: memberRef }", "belongsTo: { nobody: memberRef }", "UNKNOWN_PARENT")]
    [InlineData("belongsTo: { members: memberRef }", "belongsTo: { members: nope }", "UNKNOWN_PARENT_COLUMN")]
    [InlineData("salary:    { header: Salary, type: Decimal }", "salary:    { header: Member Ref, type: Decimal }", "DUPLICATE_COLUMN_HEADER")]
    [InlineData("salary:    { header: Salary, type: Decimal }", "salary:    { header: Salary, type: Date }", "DATE_FORMATS_MISSING")]
    [InlineData("salary:    { header: Salary, type: Decimal }", "salary:    { header: Salary, pattern: '(' }", "INVALID_PATTERN")]
    [InlineData("salary:    { header: Salary, type: Decimal }", "salary:    { header: Salary, lookup: nope }", "UNKNOWN_LOOKUP")]
    [InlineData("  members:\n    key: memberRef", "  members:\n    headerRow: 0\n    key: memberRef", "HEADER_ROW_INVALID")]
    [InlineData("version: 1", "version: 0", "VERSION_INVALID")]
    public void Each_structural_problem_has_a_stable_code(string find, string replace, string code)
    {
        CodesFor(Valid.Replace(find, replace, StringComparison.Ordinal)).Should().Contain(code);
    }

    [Fact]
    public void A_file_must_come_after_the_file_it_belongs_to_and_that_file_needs_a_key()
    {
        const string yaml = """
            key: k
            version: 1
            files:
              child:
                belongsTo: { root: ref }
                columns: { ref: { header: Ref } }
              root:
                columns: { ref: { header: Ref } }
            """;

        CodesFor(yaml).Should().Contain(["PARENT_DECLARED_LATER", "PARENT_WITHOUT_ROW_KEY"]);
    }

    [Fact]
    public void A_run_with_an_invalid_profile_reads_nothing_and_lists_every_problem()
    {
        var act = () => Onboard.Run(Valid.Replace("key: memberRef", "key: nope", StringComparison.Ordinal), [("members", "Member Ref,Salary\n"), ("salaries", "Member Ref,Amount\n")]);

        act.Should().Throw<InvalidSourceProfileException>().Which.Diagnostics.Select(d => d.Code).Should().Contain("UNKNOWN_ROW_KEY");
    }

    [Fact]
    public void Anchors_and_aliases_are_refused()
    {
        var act = () => WorkspaceYaml.Deserialize<SourceProfile>("key: &name k\nversion: 1\ntitle: *name\n", "source profile");

        act.Should().Throw<WorkspaceYamlException>().WithMessage("*Anchors and aliases*");
    }

    [Fact]
    public void Unknown_keys_are_reported_with_their_position()
    {
        var act = () => WorkspaceYaml.Deserialize<SourceProfile>("key: k\nversion: 1\nfile: {}\n", "source profile");

        act.Should().Throw<WorkspaceYamlException>().WithMessage("The source profile, line 3*");
    }
}

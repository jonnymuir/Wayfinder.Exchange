using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>A workspace is checked without its extract, so every pull request to its repository can be.</summary>
public sealed class WorkspaceCheckTests
{
    private const string Mapping = "incumbents/oldclub/mapping.yaml";
    private const string Source = "incumbents/oldclub/source.yaml";
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-check");

    private WorkspaceCheckResult Check() => WorkspaceCheck.Check(
        _workspace, Directory.EnumerateFiles(_workspace, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_workspace, f)));

    private void Edit(string file, string from, string to)
    {
        var path = Path.Combine(_workspace, file);
        var text = File.ReadAllText(path);
        text.Should().Contain(from);
        File.WriteAllText(path, text.Replace(from, to, StringComparison.Ordinal));
    }

    [Fact]
    public void The_worked_example_passes()
    {
        var result = Check();

        result.Problems.Should().BeEmpty();
        (result.Onboardings, result.SourceProfiles).Should().Be((1, 1));
    }

    [Fact]
    public void A_workspace_that_does_not_say_its_data_is_synthetic_keeps_no_data_files()
    {
        Edit("workspace.yaml", "data: synthetic\n", "");

        Check().Problems.Should().OnlyContain(p => p.Code == "DATA_FILE_IN_WORKSPACE")
            .And.Subject.Select(p => p.File).Should().Equal(
                "onboardings/juggling-club/extract/addresses.csv", "onboardings/juggling-club/extract/members.csv", "onboardings/juggling-club/extract/payments.csv");
    }

    [Fact]
    public void An_onboarding_that_does_not_fit_its_mapping_and_a_broken_source_profile_are_reported_in_their_files()
    {
        Edit(Mapping, "first_name:    trim(firstName)", "first_name:    trim(nickname)");
        Edit(Source, "    key: memberNo\n", "    key: memberNumber\n");

        var problems = Check().Problems;

        problems.Should().Contain(p => p.File == "onboardings/juggling-club/onboarding.yaml")
            .And.Contain(p => p.File == Source);
    }

    [Theory]
    [InlineData(Mapping, "AB123456C", true)]
    [InlineData(Source, "AB 12 34 56 C", true)]
    [InlineData(Mapping, "QQ123456C", false)]
    [InlineData("onboardings/juggling-club/onboarding.yaml", "AB123456C", false)]
    public void A_source_profile_or_mapping_holds_no_real_national_insurance_number(string file, string value, bool refused)
    {
        File.AppendAllText(Path.Combine(_workspace, file), $"# For example {value}\n");

        Check().Problems.Any(p => p.Code == "PERSONAL_DATA_IN_SHARED_FILE" && p.File == file).Should().Be(refused);
    }

    [Fact]
    public void A_workspace_on_another_version_is_reported_and_nothing_else_is_checked()
    {
        Edit("workspace.yaml", $"exchange: {ExchangeVersion.Current}", "exchange: 0.0.1");

        Check().Problems.Should().ContainSingle().Which.Should().Be(new WorkspaceProblem("workspace.yaml", "EXCHANGE_VERSION_MISMATCH", Check().Problems[0].Message));
    }
}

using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>A large extract runs as a sample of its members: the first, every one an override or example names, and all their rows.</summary>
public class ExtractSampleTests
{
    private static readonly OnboardingInputs JugglingClub = Wayfinder.Exchange.Onboarding.Workspace.Load(Path.Combine("examples", "juggling-club", "onboardings", "juggling-club", "onboarding.yaml"));

    private static IEnumerable<string> Column(OnboardingInputs inputs, string file, int column) =>
        inputs.Files.Single(f => f.Name == file).Rows().Skip(1).Select(row => row.Cells.Single(c => c.Column == column).Value);

    [Fact]
    public void A_sample_holds_the_first_members_every_member_named_and_every_row_that_belongs_to_them()
    {
        var sample = ExtractSample.Of(JugglingClub, members: 1);

        // JC0001 is first; JC0004 and JC0007 are overridden or examples, and R1012, overridden, is JC0002's.
        Column(sample.Inputs, "members", 1).Should().Equal("JC0001", "JC0002", "JC0004", "JC0007");
        Column(sample.Inputs, "payments", 2).Distinct().Should().BeEquivalentTo(["JC0001", "JC0002", "JC0004", "JC0007"]);
        Column(sample.Inputs, "payments", 2).Should().HaveCount(Column(JugglingClub, "payments", 2).Count(m => m is "JC0001" or "JC0002" or "JC0004" or "JC0007"));
        (sample.Members, sample.Of).Should().Be((4, 10));
    }

    [Fact]
    public void A_sample_runs_with_its_overrides_and_examples_and_leaves_out_the_checks_that_count_the_whole_extract()
    {
        var sample = ExtractSample.Of(JugglingClub, members: 1);

        var record = SampledExtract.Record(OnboardingRunner.Run(sample.Inputs, TimeProvider.System).Record);

        record.OverridesApplied.Should().Be(3);
        record.Checks.Controls.Should().BeEmpty();
        record.Checks.Reconciliations.Should().BeEmpty();
        record.Checks.Examples.Should().OnlyContain(e => e.Passed);
        record.Passed.Should().BeTrue();
    }

    [Fact]
    public void A_small_file_nothing_belongs_to_is_kept_whole()
    {
        var inputs = JugglingClub with
        {
            SourceYaml = JugglingClub.SourceYaml.Replace("lookups:", "  clubs:\n    key: clubNo\n    columns:\n      clubNo: { header: Club No }\nlookups:", StringComparison.Ordinal),
            Files = [.. JugglingClub.Files, new ExtractFile("clubs", CsvSourceReader.Read(new MemoryStream("Club No\nC1\nC2\nC3\n"u8.ToArray())))],
        };

        Column(ExtractSample.Of(inputs, members: 1).Inputs, "clubs", 1).Should().Equal("C1", "C2", "C3");
    }

    [Fact]
    public void Only_an_extract_over_twenty_megabytes_on_disk_is_large()
    {
        ExtractSample.IsLarge(JugglingClub).Should().BeFalse();
        ExtractSample.IsLarge(Wayfinder.Exchange.Onboarding.Workspace.Load(Path.Combine(LargeWorkspace.Write(), LargeWorkspace.Onboarding))).Should().BeTrue();
    }

    [Fact]
    public void A_sample_is_taken_once_and_kept_until_the_extract_source_profile_or_onboarding_changes()
    {
        var inputs = Wayfinder.Exchange.Onboarding.Workspace.Load(Path.Combine(LargeWorkspace.Write(), LargeWorkspace.Onboarding));
        var cache = new ExtractSampleCache();

        var first = cache.For(inputs).Sample;

        cache.For(inputs with { MappingYaml = inputs.MappingYaml + "\n" }).Sample.Should().BeSameAs(first);
        cache.For(inputs with { OnboardingYaml = inputs.OnboardingYaml + "\n" }).Sample.Should().NotBeSameAs(first);
        cache.For(JugglingClub).Sample.Should().BeNull();
    }
}

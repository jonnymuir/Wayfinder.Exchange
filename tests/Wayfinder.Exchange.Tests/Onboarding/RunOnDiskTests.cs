using System.Text;
using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>
/// A run kept on disk, for an extract of any size, gives exactly the result and run record of the same run
/// held in memory, whatever is wrong in the extract.
/// </summary>
public class RunOnDiskTests
{
    /// <summary>The juggling club with a duplicate member, a duplicate receipt, a payment for nobody and an address with no member.</summary>
    private static string BrokenWorkspace()
    {
        var source = Path.Combine("examples", "juggling-club");
        var folder = Directory.CreateTempSubdirectory("exchange-on-disk").FullName;
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        var extract = Path.Combine(folder, "onboardings", "juggling-club", "extract");
        File.AppendAllText(Path.Combine(extract, "members.csv"), "JC0003,Cai,Duplicate,01/01/1980,01/01/2010,B,cai@example.org\n");
        File.AppendAllText(Path.Combine(extract, "payments.csv"), "R1001,JC0002,2026-02-05,45.00,S\nR1099,JC9999,2026-02-05,45.00,S\nR1098,JC0003,2026-02-05,45.00,S\n");
        File.AppendAllText(Path.Combine(extract, "addresses.csv"), ",1 Nowhere Road,Leeds,LS1 1AA\n");
        return Path.Combine(folder, "onboardings", "juggling-club", "onboarding.yaml");
    }

    [Fact]
    public void A_run_kept_on_disk_gives_exactly_the_result_and_record_of_the_run_in_memory()
    {
        var inputs = Wayfinder.Exchange.Onboarding.Workspace.Load(BrokenWorkspace());
        var inMemory = OnboardingRunner.Run(inputs, new OnboardingTests.FixedClock());

        using var onDisk = OnboardingRunner.RunOnDisk(inputs, new OnboardingTests.FixedClock());
        using var written = new MemoryStream();
        onDisk.WriteResult(written);

        inMemory.Record.IssuesByCode.Keys.Should().Contain(["DUPLICATE_KEY", "ORPHAN_ROW", "AMBIGUOUS_PARENT", "AGGREGATE_HELD", "REQUIRED_MISSING"]);
        Encoding.UTF8.GetString(written.ToArray()).Should().Be(inMemory.Result.ToJson());
        onDisk.Record.ToJson().Should().Be(inMemory.Record.ToJson());
        var plan = onDisk.Plan();
        plan.All().Should().BeEquivalentTo(inMemory.Plan.Records, options => options.WithStrictOrdering());
        (plan.Count, plan.HeldAggregates).Should().Be((inMemory.Plan.Records.Count, inMemory.Plan.HeldAggregates));
    }
}

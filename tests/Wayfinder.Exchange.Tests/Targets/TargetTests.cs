using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Targets;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Targets;

/// <summary>Only whole aggregates are committed; a second file updates, keeps and replaces rows; every row keeps its lineage.</summary>
public class TargetTests
{
    private static readonly string Folder = Path.Combine("examples", "membership");
    private static readonly string Yaml = File.ReadAllText(Path.Combine(Folder, "membership.yaml"));
    private static readonly MappingBlueprint Blueprint = MappingBlueprintYaml.Deserialize(Yaml);
    private static readonly DateTimeOffset At = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private static SimulationResult Simulate(params SourceCorrection[] corrections) =>
        BatchSimulator.Simulate(
            Yaml,
            XlsxSourceReader.Read(new MemoryStream(ExampleWorkbook.Build(Folder, "Members", "Salaries"))),
            corrections: corrections);

    private static BatchLineage Lineage(string batchId, SimulationResult result) =>
        new(batchId, result.BlueprintKey, result.BlueprintVersion, result.BlueprintHash, result.SourceFileHash, At);

    [Fact]
    public void A_commit_plan_holds_only_the_aggregates_that_can_commit()
    {
        var plan = CommitPlan.From(Blueprint, Simulate());

        plan.Records.Where(r => r.RecordSet == "members").Select(r => r.Key).Should().Equal("M000001", "M000003", "M000006");
        plan.Records.Where(r => r.RecordSet == "salaries").Select(r => r.Key).Should().Equal("M000001/1", "M000001/2", "M000003/1", "M000006/1");
        plan.HeldAggregates.Should().Be(3);
    }

    [Fact]
    public void A_first_commit_inserts_every_planned_row_with_its_lineage()
    {
        var target = new InMemoryExchangeTarget();
        var result = Simulate();
        var plan = CommitPlan.From(Blueprint, result);

        var receipt = target.Commit(plan, Lineage("batch-1", result));

        receipt.Diff.RecordSets.Should().BeEquivalentTo([
            new RecordSetDiff("members", 3, 0, 0, 0),
            new RecordSetDiff("salaries", 4, 0, 0, 0)]);
        target.Records.Should().HaveCount(7).And.OnlyContain(r => r.Lineage.BatchId == "batch-1");
        target.Records.Single(r => r.Key == "M000003").SourceRow.Should().Be("Members!R5");
    }

    [Fact]
    public void After_review_a_replay_commits_the_corrected_aggregates_and_names_who_corrected_them()
    {
        var target = new InMemoryExchangeTarget();
        var first = Simulate();
        target.Commit(CommitPlan.From(Blueprint, first), Lineage("batch-1", first));
        var correction = new SourceCorrection("Salaries!R4", "salary", "38000", "data.officer", At);

        var replay = Simulate(correction);
        var plan = CommitPlan.From(Blueprint, replay);
        var diff = target.Diff(plan);
        var receipt = target.Commit(plan, Lineage("batch-2", replay));

        diff.Should().BeEquivalentTo(receipt.Diff);
        receipt.Diff.RecordSets.Should().BeEquivalentTo([
            new RecordSetDiff("members", 1, 0, 3, 0),
            new RecordSetDiff("salaries", 2, 0, 4, 0)]);
        target.Records.Single(r => r.Key == "M000002/1").Corrections.Should().Equal(correction);
    }

    [Fact]
    public void Committing_the_same_plan_twice_changes_nothing_the_second_time()
    {
        var target = new InMemoryExchangeTarget();
        var result = Simulate();
        var plan = CommitPlan.From(Blueprint, result);
        target.Commit(plan, Lineage("batch-1", result));

        target.Diff(plan).RecordSets.Should().OnlyContain(set => set.Inserts == 0 && set.Updates == 0 && set.Deletes == 0);
    }

    [Fact]
    public void A_child_missing_from_a_later_file_is_removed_and_a_changed_value_is_an_update()
    {
        var target = new InMemoryExchangeTarget();
        var result = Simulate();
        target.Commit(CommitPlan.From(Blueprint, result), Lineage("batch-1", result));
        var fewer = new CommitPlan(
            [
                .. CommitPlan.From(Blueprint, result).Records.Where(r => r.Key != "M000001/2" && r.Key != "M000001"),
                Changed(target.Records.Single(r => r.Key == "M000001")),
            ],
            0);

        var diff = target.Diff(fewer);

        diff.RecordSets.Single(s => s.RecordSet == "members").Updates.Should().Be(1);
        diff.RecordSets.Single(s => s.RecordSet == "salaries").Deletes.Should().Be(1);
    }

    private static PlannedRecord Changed(TargetRecord record) =>
        new(record.RecordSet, record.Key, new Dictionary<string, object?>(record.Values) { ["status"] = "Pensioner" }, record.SourceRow, []);

    [Fact]
    public void A_rejected_batch_plans_nothing()
    {
        var rejected = Simulate(new SourceCorrection("Members!R99", "status", "A", "a", At));

        CommitPlan.From(Blueprint, rejected).Records.Should().BeEmpty();
    }
}

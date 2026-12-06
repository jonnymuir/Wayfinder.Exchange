using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Targets;
using Wayfinder.Models.ServiceDesign;
using static Wayfinder.Exchange.SupportSystem.ExchangeSupportSystem;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>A batch run with its corrections, and the plan a commit of it would write.</summary>
internal sealed record ExchangeBatch(ExchangeBlueprintCatalog.Entry Entry, RawBatchSnapshot Snapshot, IReadOnlyList<SourceCorrection> Corrections, SimulationResult Result)
{
    public CommitPlan Plan { get; } = CommitPlan.From(Entry.Blueprint, Result);
}

/// <summary>Turns a batch into the outcome Wayfinder receives: review files and counts for a simulation, the receipt for a commit.</summary>
internal sealed class ExchangeOutcomes(ExchangeHost host, SupportSystemInvocationContext context)
{
    public async Task<SupportSystemOutcome> SimulatedAsync(ExchangeBatch batch, CancellationToken ct)
    {
        var raw = SourceView.Of(batch.Entry.Blueprint, batch.Snapshot, batch.Corrections);
        var targetDiff = host.Target.Diff(batch.Plan);
        var diff = targetDiff.RecordSets;
        var payload = new JsonObject
        {
            [Outputs.BatchIssues] = TargetProblem.Describe(targetDiff.Problems),
            [Outputs.CommittableAggregates] = batch.Result.Summary.CommittableAggregates,
            [Outputs.HeldAggregates] = batch.Result.Summary.HeldAggregates,
            [Outputs.PendingInserts] = diff.Sum(set => set.Inserts),
            [Outputs.PendingUpdates] = diff.Sum(set => set.Updates),
            [Outputs.PendingRemovals] = diff.Sum(set => set.Deletes),
        };
        foreach (var (definition, set) in batch.Entry.Blueprint.RecordSets.Zip(batch.Result.RecordSets))
        {
            var csv = ReviewFile.Write(definition, set, raw[definition.Key]);
            payload[ResponseFileOutput(definition.Key)] = await SaveAsync(ResponseFileOutput(definition.Key), $"{definition.Key}-review.csv", csv, ct);
        }

        return new SupportSystemOutcome { OutcomeKey = SimulatedOutcome, ResultPayload = payload };
    }

    public SupportSystemOutcome Commit(ExchangeBatch batch)
    {
        var result = batch.Result;
        var lineage = new BatchLineage(
            context.InvocationId, result.BlueprintKey, result.BlueprintVersion, result.BlueprintHash, result.SourceFileHash, host.Clock.GetUtcNow());
        CommitReceipt receipt;
        try
        {
            receipt = host.Target.Commit(batch.Plan, lineage);
        }
        catch (TargetRejectedException ex)
        {
            return Rejected(ex.Message);
        }

        return new SupportSystemOutcome
        {
            OutcomeKey = CommittedOutcome,
            ResultPayload = new JsonObject
            {
                [Outputs.CommittedBatchId] = receipt.BatchId,
                [Outputs.CommittedRecords] = receipt.CommittedRecords,
                [Outputs.InsertedRecords] = receipt.Diff.RecordSets.Sum(set => set.Inserts),
                [Outputs.UpdatedRecords] = receipt.Diff.RecordSets.Sum(set => set.Updates),
                [Outputs.RemovedRecords] = receipt.Diff.RecordSets.Sum(set => set.Deletes),
                [Outputs.HeldAggregates] = receipt.HeldAggregates,
                [Outputs.BatchIssues] = "",
            },
        };
    }

    private async Task<JsonNode?> SaveAsync(string fieldKey, string fileName, string csv, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        await using var content = new MemoryStream(bytes);
        var storageKey = await host.Files.SaveAsync(context.InstanceId, fieldKey, content, fileName, ct);
        return JsonSerializer.SerializeToNode(new ServiceRequestFileReference
        {
            StorageKey = storageKey,
            OriginalFileName = fileName,
            ContentType = "text/csv",
            SizeBytes = bytes.LongLength,
        });
    }

    public static SupportSystemOutcome Rejected(string reasons) => new()
    {
        OutcomeKey = RejectedOutcome,
        ResultPayload = new JsonObject { [Outputs.BatchIssues] = reasons.ToString(CultureInfo.InvariantCulture) },
    };
}

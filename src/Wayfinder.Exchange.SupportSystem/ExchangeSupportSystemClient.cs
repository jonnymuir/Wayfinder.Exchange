using System.Collections.Concurrent;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;
using Wayfinder.Exchange.Targets;
using Wayfinder.Services.Calculations;
using static Wayfinder.Exchange.SupportSystem.ExchangeSupportSystem;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>What the bridge needs from its host: file storage, the target, review datasets, a clock and any function packs.</summary>
public sealed record ExchangeHost(
    IServiceRequestFileStorage Files,
    IExchangeTarget Target,
    IBulkDatasetStore? Datasets,
    TimeProvider Clock,
    CalculationFunctionRegistry? Functions = null);

/// <summary>
/// The in-process connection between Wayfinder and Exchange. A call does its work when invoked, in the
/// same process, and the engine's next poll collects the outcome. A simulation answers in the bulk data
/// review shape; a commit replays the batch with every correction and writes its whole aggregates to the
/// target with the batch's lineage. A file that cannot be read, or a batch rejected as a whole, is the
/// <c>rejected</c> outcome with the reasons, never an exception.
/// </summary>
public sealed class ExchangeSupportSystemClient(ExchangeBlueprintCatalog catalog, ExchangeHost host) : ISupportSystemClient
{
    private readonly ConcurrentDictionary<string, SupportSystemOutcome> _outcomes = new(StringComparer.Ordinal);

    public string SupportSystemKey => Key;

    public async Task<SupportSystemInvocationReceipt> InvokeAsync(
        string capabilityKey,
        IReadOnlyDictionary<string, SupportSystemInputValue> inputs,
        SupportSystemInvocationContext context,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(context);
        var outcome = await RunAsync(catalog.Resolve(capabilityKey), inputs, context, ct);
        _outcomes[context.InvocationId] = outcome;
        return new SupportSystemInvocationReceipt { ExternalReference = context.InvocationId };
    }

    public Task<SupportSystemOutcome?> CheckStatusAsync(string capabilityKey, SupportSystemInvocationReceipt receipt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return Task.FromResult(_outcomes.TryRemove(receipt.ExternalReference, out var outcome) ? outcome : null);
    }

    private async Task<SupportSystemOutcome> RunAsync(
        (ExchangeBlueprintCatalog.Operation Operation, ExchangeBlueprintCatalog.Entry Entry) capability,
        IReadOnlyDictionary<string, SupportSystemInputValue> inputs,
        SupportSystemInvocationContext context,
        CancellationToken ct)
    {
        var (operation, entry) = capability;
        var file = inputs.GetValueOrDefault(FileInput)?.FileReference;
        if (file is null)
        {
            return ExchangeOutcomes.Rejected("No file was uploaded.");
        }

        RawBatchSnapshot snapshot;
        try
        {
            snapshot = await SourceFiles.ReadAsync(host.Files, file, ct);
        }
        catch (SourceReadException ex)
        {
            return ExchangeOutcomes.Rejected($"{ex.Code}: {ex.Message}");
        }

        var corrections = await DatasetCorrections.ReadAsync(new(host.Datasets, context.InstanceId), entry.Blueprint, inputs, ct);
        var batch = new ExchangeBatch(entry, snapshot, corrections, BatchSimulator.Simulate(entry.Yaml, snapshot, host.Functions, corrections));
        if (batch.Result.Status == BatchStatus.Rejected)
        {
            return ExchangeOutcomes.Rejected(string.Join(" ", batch.Result.BatchIssues.Select(issue => issue.Message)));
        }

        var outcomes = new ExchangeOutcomes(host, context);
        return operation == ExchangeBlueprintCatalog.Operation.Commit ? outcomes.Commit(batch) : await outcomes.SimulatedAsync(batch, ct);
    }
}

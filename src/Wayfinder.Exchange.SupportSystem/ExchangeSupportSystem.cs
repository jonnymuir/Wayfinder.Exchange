using Wayfinder.Exchange.Blueprints;
using Wayfinder.Models.ServiceDesign.Components;
using Wayfinder.Models.ServiceDesign.SupportSystems;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>
/// Exchange as a Wayfinder support system: the Support Systems lane of the service blueprint. Each
/// mapping blueprint the host publishes gets two capabilities, shaped by its record sets:
/// <list type="bullet">
/// <item><c>simulate-{key}</c> runs the batch (with people's corrections, on a replay) and answers in
/// the bulk data review shape: one response file per record set, plus the batch's status and the
/// diff a commit would make.</item>
/// <item><c>commit-{key}</c> replays the batch the same way and commits its whole aggregates to the
/// host's target.</item>
/// </list>
/// Both take the uploaded <c>file</c>, and for each record set the id of the bulk dataset its review
/// produced (<c>{recordSet}Dataset</c>), blank on the first round.
/// </summary>
public static class ExchangeSupportSystem
{
    public const string Key = "wayfinder-exchange";

    public const string SimulatedOutcome = "simulated";
    public const string RejectedOutcome = "rejected";
    public const string CommittedOutcome = "committed";

    public const string FileInput = "file";

    public static string SimulateCapability(string blueprintKey) => $"simulate-{blueprintKey}";

    public static string CommitCapability(string blueprintKey) => $"commit-{blueprintKey}";

    public static string DatasetInput(string recordSet) => $"{recordSet}Dataset";

    public static string ResponseFileOutput(string recordSet) => $"{recordSet}ResponseFile";

    /// <summary>The batch's outputs, the same for every blueprint.</summary>
    public static class Outputs
    {
        public const string BatchIssues = "batchIssues";
        public const string CommittableAggregates = "committableAggregates";
        public const string HeldAggregates = "heldAggregates";
        public const string PendingInserts = "pendingInserts";
        public const string PendingUpdates = "pendingUpdates";
        public const string PendingRemovals = "pendingRemovals";
        public const string CommittedBatchId = "committedBatchId";
        public const string CommittedRecords = "committedRecords";
        public const string InsertedRecords = "insertedRecords";
        public const string UpdatedRecords = "updatedRecords";
        public const string RemovedRecords = "removedRecords";
    }

    /// <summary>Registers the support system with Wayfinder, once, at startup and before the engine reads any blueprint.</summary>
    public static void Register(IEnumerable<MappingBlueprint> blueprints) => SupportSystemRegistry.Register(Describe(blueprints));

    public static SupportSystemDescriptor Describe(IEnumerable<MappingBlueprint> blueprints) => new()
    {
        Key = Key,
        DisplayName = "Wayfinder Exchange",
        Description = "Maps and validates data files against versioned mapping blueprints, and commits clean records to a target.",
        Capabilities = [.. blueprints.SelectMany(blueprint => new[] { Simulate(blueprint), Commit(blueprint) })],
    };

    private static SupportSystemCapabilityDescriptor Simulate(MappingBlueprint blueprint) => new()
    {
        Key = SimulateCapability(blueprint.Key),
        DisplayName = $"Check a {Title(blueprint)} file",
        Description = "Maps and validates every row, and returns each record set's rows with their errors and warnings for review.",
        Inputs = Inputs(blueprint),
        Outputs =
        [
            .. blueprint.RecordSets.Select(set => Output(ResponseFileOutput(set.Key), $"{set.Key} rows for review")),
            Output(Outputs.BatchIssues, "Problems with the file as a whole"),
            Output(Outputs.CommittableAggregates, "Records ready to commit", ComponentPropertyValueKind.Number),
            Output(Outputs.HeldAggregates, "Records held for review", ComponentPropertyValueKind.Number),
            Output(Outputs.PendingInserts, "Rows a commit would add", ComponentPropertyValueKind.Number),
            Output(Outputs.PendingUpdates, "Rows a commit would change", ComponentPropertyValueKind.Number),
            Output(Outputs.PendingRemovals, "Rows a commit would remove", ComponentPropertyValueKind.Number),
        ],
        SupportedCompletionModes = [SupportSystemCompletionMode.Poll],
        Outcomes =
        [
            new() { Key = SimulatedOutcome, DisplayName = "Checked" },
            new() { Key = RejectedOutcome, DisplayName = "Rejected" },
        ],
    };

    private static SupportSystemCapabilityDescriptor Commit(MappingBlueprint blueprint) => new()
    {
        Key = CommitCapability(blueprint.Key),
        DisplayName = $"Commit a {Title(blueprint)} file",
        Description = "Replays the batch with every correction made in review and commits its complete records to the target.",
        Inputs = Inputs(blueprint),
        Outputs =
        [
            Output(Outputs.CommittedBatchId, "Batch reference"),
            Output(Outputs.CommittedRecords, "Rows committed", ComponentPropertyValueKind.Number),
            Output(Outputs.InsertedRecords, "Rows added", ComponentPropertyValueKind.Number),
            Output(Outputs.UpdatedRecords, "Rows changed", ComponentPropertyValueKind.Number),
            Output(Outputs.RemovedRecords, "Rows removed", ComponentPropertyValueKind.Number),
            Output(Outputs.HeldAggregates, "Records held back", ComponentPropertyValueKind.Number),
            Output(Outputs.BatchIssues, "Problems with the file as a whole"),
        ],
        SupportedCompletionModes = [SupportSystemCompletionMode.Poll],
        Outcomes =
        [
            new() { Key = CommittedOutcome, DisplayName = "Committed" },
            new() { Key = RejectedOutcome, DisplayName = "Rejected" },
        ],
    };

    private static List<ComponentPropertyDescriptor> Inputs(MappingBlueprint blueprint) =>
    [
        new()
        {
            Key = FileInput, Title = "Data file", Description = "The file-upload field holding the CSV or .xlsx file.",
            ValueKind = ComponentPropertyValueKind.String, Format = "field-ref", Required = true,
        },
        .. blueprint.RecordSets.Select(set => new ComponentPropertyDescriptor
        {
            Key = DatasetInput(set.Key), Title = $"{set.Key} review dataset",
            Description = $"The bulk dataset id the review of {set.Key} produced; blank on the first round.",
            ValueKind = ComponentPropertyValueKind.String, Format = "field-ref",
        }),
    ];

    private static ComponentPropertyDescriptor Output(string key, string title, ComponentPropertyValueKind kind = ComponentPropertyValueKind.String) =>
        new() { Key = key, Title = title, ValueKind = kind };

    private static string Title(MappingBlueprint blueprint) => string.IsNullOrWhiteSpace(blueprint.Title) ? blueprint.Key : blueprint.Title;
}

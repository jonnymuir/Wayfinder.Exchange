using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Targets;

/// <summary>
/// One record a commit would write: its record set, the key the target stores it under, its mapped
/// values, the source row it came from and any people's corrections to it.
/// </summary>
public sealed record PlannedRecord(
    string RecordSet,
    string Key,
    IReadOnlyDictionary<string, object?> Values,
    string SourceRow,
    IReadOnlyList<SourceCorrection> Corrections);

/// <summary>
/// What a commit of a simulation result would write: every row of every aggregate that can commit,
/// and nothing from a held aggregate, an orphan or a rejected batch. A record set with a
/// <c>rowKey</c> is keyed by it; a child record set without one is keyed by its parent's key and its
/// position among that parent's rows (<c>M000001/2</c>), so a target can replace a parent's children.
/// </summary>
public sealed record CommitPlan(IReadOnlyList<PlannedRecord> Records, int HeldAggregates)
{
    public static CommitPlan From(MappingBlueprint blueprint, SimulationResult result)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        ArgumentNullException.ThrowIfNull(result);
        if (result.Status == BatchStatus.Rejected)
        {
            return new CommitPlan([], result.Summary.CommittableAggregates + result.Summary.HeldAggregates);
        }

        var rootKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var records = new List<PlannedRecord>();
        foreach (var (definition, set) in blueprint.RecordSets.Zip(result.RecordSets))
        {
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in set.Rows.Where(Commits))
            {
                var key = KeyFor(definition, row, rootKeys, positions);
                rootKeys.TryAdd(row.RowKey, key);
                records.Add(new PlannedRecord(set.Key, key, row.Values, row.RowKey, row.Corrections ?? []));
            }
        }

        return new CommitPlan(records, result.Summary.HeldAggregates);
    }

    private static bool Commits(SimulatedRow row) =>
        row.AggregateKey is not null && row.Status is RowStatus.Clean or RowStatus.Warning;

    private static string KeyFor(RecordSetDefinition definition, SimulatedRow row, Dictionary<string, string> rootKeys, Dictionary<string, int> positions)
    {
        if (definition.RowKey is not null)
        {
            return BusinessKey.Text(row.Values[definition.RowKey])!;
        }

        var parentKey = rootKeys.GetValueOrDefault(row.AggregateKey!) ?? row.AggregateKey!;
        positions[parentKey] = positions.GetValueOrDefault(parentKey) + 1;
        return $"{parentKey}/{positions[parentKey]}";
    }
}

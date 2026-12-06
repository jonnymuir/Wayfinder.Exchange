using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>The mapping blueprints a host publishes, each with its exact text (which a result's hash names) and its parsed model.</summary>
public sealed class ExchangeBlueprintCatalog
{
    private readonly Dictionary<string, Entry> _byCapability = new(StringComparer.Ordinal);

    public sealed record Entry(string Yaml, MappingBlueprint Blueprint);

    internal enum Operation { Simulate, Commit }

    /// <exception cref="ArgumentException">A blueprint does not parse or validate, repeats a key, or uses a column key Exchange reserves.</exception>
    public ExchangeBlueprintCatalog(IEnumerable<string> blueprintYaml)
    {
        ArgumentNullException.ThrowIfNull(blueprintYaml);
        foreach (var yaml in blueprintYaml)
        {
            var blueprint = MappingBlueprintYaml.Deserialize(yaml);
            Check(blueprint);
            var entry = new Entry(yaml, blueprint);
            if (!_byCapability.TryAdd(ExchangeSupportSystem.SimulateCapability(blueprint.Key), entry))
            {
                throw new ArgumentException($"More than one mapping blueprint is called '{blueprint.Key}'.");
            }

            _byCapability[ExchangeSupportSystem.CommitCapability(blueprint.Key)] = entry;
        }
    }

    public IEnumerable<MappingBlueprint> Blueprints =>
        _byCapability.Where(pair => pair.Key.StartsWith("simulate-", StringComparison.Ordinal)).Select(pair => pair.Value.Blueprint);

    internal (Operation Operation, Entry Entry) Resolve(string capabilityKey) =>
        _byCapability.TryGetValue(capabilityKey, out var entry)
            ? (capabilityKey.StartsWith("commit-", StringComparison.Ordinal) ? Operation.Commit : Operation.Simulate, entry)
            : throw new InvalidOperationException($"Wayfinder Exchange has no capability called '{capabilityKey}'.");

    private static void Check(MappingBlueprint blueprint)
    {
        var problems = MappingBlueprintValidator.Validate(blueprint)
            .Where(diagnostic => diagnostic.Code != "PACK_UNAVAILABLE")
            .Select(diagnostic => $"{diagnostic.Code} at {diagnostic.Path}")
            .Concat(blueprint.RecordSets.SelectMany(set => set.Columns)
                .Where(column => ReviewFile.Reserved.Contains(column.Key))
                .Select(column => $"column key '{column.Key}' is reserved for the review file"))
            .ToList();
        if (problems.Count > 0)
        {
            throw new ArgumentException($"Mapping blueprint '{blueprint.Key}' cannot be published: {string.Join("; ", problems)}.");
        }
    }
}

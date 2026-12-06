using System.Collections.Concurrent;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>A stored mapping blueprint: its key, version, title and exact text.</summary>
public sealed record StoredMappingBlueprint(string Key, int Version, string? Title, string Yaml);

/// <summary>
/// Where a host keeps its mapping blueprints. A save replaces the blueprint with its key, and a save is
/// refused unless its version is higher than the stored one, so a published version never changes
/// underneath the results that name it.
/// </summary>
public interface IMappingBlueprintStore
{
    Task<IReadOnlyList<StoredMappingBlueprint>> ListAsync(CancellationToken ct = default);

    Task<StoredMappingBlueprint?> ReadAsync(string key, CancellationToken ct = default);

    /// <returns>Null when saved, or why the save was refused.</returns>
    Task<string?> SaveAsync(StoredMappingBlueprint blueprint, CancellationToken ct = default);
}

/// <summary>A store that keeps blueprints in memory, for tests and the reference app.</summary>
public sealed class InMemoryMappingBlueprintStore : IMappingBlueprintStore
{
    private readonly ConcurrentDictionary<string, StoredMappingBlueprint> _blueprints = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<StoredMappingBlueprint>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<StoredMappingBlueprint>>([.. _blueprints.Values.OrderBy(b => b.Key, StringComparer.Ordinal)]);

    public Task<StoredMappingBlueprint?> ReadAsync(string key, CancellationToken ct = default) =>
        Task.FromResult(_blueprints.GetValueOrDefault(key));

    public Task<string?> SaveAsync(StoredMappingBlueprint blueprint, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        var refused = (string?)null;
        _blueprints.AddOrUpdate(
            blueprint.Key,
            blueprint,
            (_, stored) =>
            {
                if (blueprint.Version > stored.Version)
                {
                    return blueprint;
                }

                refused = $"Version {stored.Version} of '{blueprint.Key}' is already saved; save it as a higher version.";
                return stored;
            });
        return Task.FromResult(refused);
    }
}

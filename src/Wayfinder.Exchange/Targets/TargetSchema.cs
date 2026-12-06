namespace Wayfinder.Exchange.Targets;

/// <summary>One column of a target table: its name, its type in the target's own terms, and whether it must have a value.</summary>
public sealed record TargetColumn(string Name, string Type, bool Required, string? Description = null);

/// <summary>One target table and its columns.</summary>
public sealed record TargetTable(string Name, IReadOnlyList<TargetColumn> Columns, string? Description = null);

/// <summary>
/// What a target can hold, so an author (often an agent) can map a file onto it: its tables and
/// columns. A host registers one per target; the SQL Server target reads it from the database.
/// </summary>
public interface ITargetSchemaProvider
{
    Task<IReadOnlyList<TargetTable>> GetTablesAsync(CancellationToken ct = default);
}

/// <summary>A target schema the host declares in code, such as the reference app's.</summary>
public sealed class FixedTargetSchema(IReadOnlyList<TargetTable> tables) : ITargetSchemaProvider
{
    public Task<IReadOnlyList<TargetTable>> GetTablesAsync(CancellationToken ct = default) => Task.FromResult(tables);
}

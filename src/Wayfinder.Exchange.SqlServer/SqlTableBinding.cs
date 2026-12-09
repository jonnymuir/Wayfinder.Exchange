namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// A column whose value is looked up in another table: the value read from the file is matched against
/// <see cref="MatchColumn"/> and the row's <see cref="IdColumn"/> is written instead, such as a member
/// reference written as the member's id. A value with no match is a problem, never a null.
/// </summary>
internal sealed record SqlForeignKey(string Table, string MatchColumn, string IdColumn);

/// <summary>
/// Where one target table of a mapping is written: its database table, which database column each column
/// goes to, the column a row is found again by, and the columns whose values are looked up in other tables.
/// </summary>
internal sealed record SqlTableBinding
{
    public required string RecordSet { get; init; }

    /// <summary>The table, optionally schema-qualified: <c>dbo.members</c>.</summary>
    public required string Table { get; init; }

    /// <summary>Column key to database column. Only these values are written.</summary>
    public required IReadOnlyDictionary<string, string> Columns { get; init; }

    /// <summary>The database column holding the row's key; one of <see cref="Columns"/>' values.</summary>
    public required string KeyColumn { get; init; }

    /// <summary>Database column to the table its value is looked up in.</summary>
    public IReadOnlyDictionary<string, SqlForeignKey> ForeignKeys { get; init; } = new Dictionary<string, SqlForeignKey>();

    /// <summary>Every column a staged row carries.</summary>
    internal IReadOnlyList<string> WrittenColumns => [.. Columns.Values.Distinct(StringComparer.Ordinal)];

    /// <summary>The columns compared to decide whether a found row changed.</summary>
    internal IReadOnlyList<string> ComparedColumns => [.. WrittenColumns.Where(column => column != KeyColumn)];
}

/// <summary>The SQL Server target's settings.</summary>
internal sealed class SqlServerTargetOptions
{
    public required string ConnectionString { get; init; }

    /// <summary>One binding per target table a load writes.</summary>
    public required IReadOnlyList<SqlTableBinding> Bindings { get; init; }

    /// <summary>The schema holding the audit tables, <c>batch</c> and <c>row_lineage</c>.</summary>
    public string AuditSchema { get; init; } = "exchange";
}

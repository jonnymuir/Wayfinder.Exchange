namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// A column whose value is looked up in another table: the value read from the file is matched against
/// <see cref="MatchColumn"/> and the row's <see cref="IdColumn"/> is written instead, such as a member
/// reference written as the member's id. A value with no match is a problem, never a null.
/// </summary>
public sealed record SqlForeignKey(string Table, string MatchColumn, string IdColumn);

/// <summary>
/// Where one record set is written: its table, which database column each column key goes to, and how
/// a row is found again. A record set with a <c>rowKey</c> is found by <see cref="KeyColumn"/>; a child
/// record set without one is found by its parent's key and its position, in <see cref="ParentColumn"/>
/// and <see cref="SequenceColumn"/>, and a parent's children are replaced as a set.
/// </summary>
public sealed record SqlTableBinding
{
    public required string RecordSet { get; init; }

    /// <summary>The table, optionally schema-qualified: <c>dbo.members</c>.</summary>
    public required string Table { get; init; }

    /// <summary>Column key to database column. Only these values are written.</summary>
    public required IReadOnlyDictionary<string, string> Columns { get; init; }

    /// <summary>The database column holding the record set's row key; one of <see cref="Columns"/>' values.</summary>
    public string? KeyColumn { get; init; }

    /// <summary>For a child record set: the record set its parent rows are in. A parent in a commit with no children in it loses its old ones.</summary>
    public string? ParentRecordSet { get; init; }

    /// <summary>For a child record set: the database column holding its parent's key.</summary>
    public string? ParentColumn { get; init; }

    /// <summary>For a child record set: the database column holding its position among its parent's rows, from 1.</summary>
    public string? SequenceColumn { get; init; }

    /// <summary>Database column to the table its value is looked up in. The column may be <see cref="ParentColumn"/>.</summary>
    public IReadOnlyDictionary<string, SqlForeignKey> ForeignKeys { get; init; } = new Dictionary<string, SqlForeignKey>();

    /// <summary>
    /// For an effective-dated table: the database column, one of <see cref="Columns"/>' values, holding
    /// the date a version applies from. A changed row closes the current version, setting
    /// <see cref="EffectiveToColumn"/> to the new version's date, and inserts the new version.
    /// </summary>
    public string? EffectiveFromColumn { get; init; }

    /// <summary>For an effective-dated table: the database column that is null on the current version.</summary>
    public string? EffectiveToColumn { get; init; }

    internal bool IsChild => ParentColumn is not null;

    internal bool IsEffectiveDated => EffectiveFromColumn is not null;

    /// <summary>The columns that find a row: the key, or the parent and position.</summary>
    internal IReadOnlyList<string> MatchColumns => IsChild ? [ParentColumn!, SequenceColumn!] : [KeyColumn!];

    /// <summary>Every column a staged row carries.</summary>
    internal IReadOnlyList<string> WrittenColumns => [.. Columns.Values.Concat(IsChild ? [ParentColumn!, SequenceColumn!] : []).Distinct(StringComparer.Ordinal)];

    /// <summary>The columns compared to decide whether a found row changed.</summary>
    internal IReadOnlyList<string> ComparedColumns =>
        [.. WrittenColumns.Where(column => !MatchColumns.Contains(column, StringComparer.Ordinal) && column != EffectiveFromColumn)];

    /// <summary>Why this binding cannot work, or null.</summary>
    internal string? Problem()
    {
        var written = WrittenColumns.ToHashSet(StringComparer.Ordinal);
        return this switch
        {
            { KeyColumn: null, ParentColumn: null } => "needs a KeyColumn, or a ParentColumn and SequenceColumn",
            { KeyColumn: not null, ParentColumn: not null } => "has both a KeyColumn and a ParentColumn",
            { ParentColumn: not null, SequenceColumn: null } or { ParentColumn: not null, ParentRecordSet: null } =>
                "has a ParentColumn without a SequenceColumn and ParentRecordSet",
            { KeyColumn: { } key } when !written.Contains(key) => $"its KeyColumn '{key}' is not one of its Columns",
            { IsEffectiveDated: true, IsChild: true } => "a child record set cannot be effective dated",
            { EffectiveFromColumn: not null, EffectiveToColumn: null } => "has an EffectiveFromColumn without an EffectiveToColumn",
            { EffectiveFromColumn: { } from } when !written.Contains(from) => $"its EffectiveFromColumn '{from}' is not one of its Columns",
            _ => ForeignKeys.Keys.FirstOrDefault(column => !written.Contains(column)) is { } unwritten
                ? $"its foreign key column '{unwritten}' is not written"
                : null,
        };
    }
}

/// <summary>The SQL Server target's settings.</summary>
public sealed class SqlServerTargetOptions
{
    public required string ConnectionString { get; init; }

    /// <summary>One binding per record set the target receives.</summary>
    public required IReadOnlyList<SqlTableBinding> Bindings { get; init; }

    /// <summary>The schema holding the audit tables, <c>batch</c> and <c>row_lineage</c>.</summary>
    public string AuditSchema { get; init; } = "exchange";
}

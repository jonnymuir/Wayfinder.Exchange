namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// One column of a table in the new system, as its database describes it: its type, its maximum length
/// for text (-1 for unlimited), whether it accepts null, whether the database fills it by default, and
/// whether it is an identity.
/// </summary>
public sealed record SchemaColumn(string Name, string DataType, int? MaxLength, bool Nullable, bool HasDefault, bool Identity)
{
    /// <summary>Whether a load must give it a value: it accepts no null and the database does not fill it.</summary>
    public bool Required => !Nullable && !HasDefault && !Identity;
}

/// <summary>One table of the new system and its columns.</summary>
public sealed record SchemaTable(string Name, IReadOnlyList<SchemaColumn> Columns)
{
    public SchemaColumn? Column(string name) => Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The new system's tables, as read from its database, for checking a mapping before anything runs.</summary>
public sealed record DatabaseSchema(IReadOnlyList<SchemaTable> Tables)
{
    public SchemaTable? Table(string name) => Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}

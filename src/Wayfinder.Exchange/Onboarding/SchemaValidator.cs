using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Checks a mapping against the new system's own schema: every target table and column exists, every
/// column the database needs a value for is filled, and each table's id strategy agrees with its id
/// column (the database generates an identity; it cannot be given one).
/// </summary>
internal static class SchemaValidator
{
    public static IReadOnlyList<BlueprintDiagnostic> Validate(OnboardingMapping mapping, DatabaseSchema schema) =>
        Check.Failures(mapping.Targets.SelectMany(t => TableChecks(t.Key, t.Value, schema.Table(t.Key))));

    private static IEnumerable<Check> TableChecks(string name, TargetTable table, SchemaTable? schema)
    {
        var path = $"targets.{name}";
        if (schema is null)
        {
            return [new(true, "TARGET_TABLE_NOT_IN_SCHEMA", path, $"The new system's database has no table '{name}'.")];
        }

        var filled = table.Columns.Keys.Concat(table.Id is { } id ? [id.Column] : []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. filled.Where(c => schema.Column(c) is null).Select(c => new Check(true, "TARGET_COLUMN_NOT_IN_SCHEMA", $"{path}.columns.{c}", $"{name} has no column '{c}' in the new system's database.")),
            .. schema.Columns.Where(c => c.Required && !filled.Contains(c.Name)).Select(c => new Check(true, "TARGET_REQUIRED_COLUMN_UNFILLED", path, $"{name}.{c.Name} must have a value in the new system, and nothing fills it.")),
            .. IdChecks(path, table.Id, table.Id is null ? null : schema.Column(table.Id.Column)),
        ];
    }

    private static IEnumerable<Check> IdChecks(string path, TargetId? id, SchemaColumn? column)
    {
        if (id is null || column is null)
        {
            return [];
        }

        return
        [
            new(id.Generated && !column.Identity && !column.HasDefault, "TARGET_ID_MISMATCH", $"{path}.id", $"{column.Name} is not an identity and has no default, so the database will not generate it."),
            new(!id.Generated && column.Identity, "TARGET_ID_MISMATCH", $"{path}.id", $"{column.Name} is an identity, so the database generates it; say generated: true."),
            new(id.Allocate == "guid" && !string.Equals(column.DataType, "uniqueidentifier", StringComparison.OrdinalIgnoreCase), "TARGET_ID_MISMATCH", $"{path}.id", $"{column.Name} is {column.DataType}, not a uniqueidentifier, so it cannot take an allocated GUID."),
        ];
    }
}

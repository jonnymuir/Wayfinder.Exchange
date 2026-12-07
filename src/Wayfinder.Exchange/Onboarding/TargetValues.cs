using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Checks a target row's values against the columns they go in, so a value the database would refuse, or
/// silently truncate, is found on its row before any load: a blank where a value is needed, text longer
/// than the column, or a value of the wrong kind (text into a number, a number into a date).
/// </summary>
internal static class TargetValues
{
    private static readonly HashSet<string> Text = new(["char", "varchar", "nchar", "nvarchar", "text", "ntext"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Numbers = new(["tinyint", "smallint", "int", "bigint", "decimal", "numeric", "money", "smallmoney", "float", "real"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Dates = new(["date", "datetime", "datetime2", "smalldatetime", "datetimeoffset"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The problems with one row's values; a reference to a generated id is checked at load, not here.</summary>
    public static IEnumerable<(string Code, string Message)> Problems(string table, IReadOnlyDictionary<string, object?> values, SchemaTable schema, IReadOnlySet<string> resolvedAtLoad)
    {
        foreach (var (name, value) in values.Where(pair => !resolvedAtLoad.Contains(pair.Key)))
        {
            if (schema.Column(name) is { } column && Problem(column, value) is { } problem)
            {
                yield return (problem.Code, $"{table}.{name}: {problem.Message}");
            }
        }
    }

    private static (string Code, string Message)? Problem(SchemaColumn column, object? value) => value switch
    {
        null when column.Required => ("TARGET_VALUE_REQUIRED", "the new system needs a value here, and it is blank."),
        null => null,
        string text when Text.Contains(column.DataType) && column.MaxLength is > 0 and var max && text.Length > max =>
            ("TARGET_VALUE_TOO_LONG", $"'{text}' is {text.Length} characters; the column holds {max}."),
        _ when !Fits(column.DataType, value) => ("TARGET_VALUE_WRONG_TYPE", $"a {value.GetType().Name} cannot go in a {column.DataType} column."),
        _ => null,
    };

    private static bool Fits(string type, object value) => value switch
    {
        string => Text.Contains(type) || (type.Equals("uniqueidentifier", StringComparison.OrdinalIgnoreCase) && Guid.TryParse((string)value, out _)),
        decimal or long or int => Numbers.Contains(type) || type.Equals("bit", StringComparison.OrdinalIgnoreCase),
        DateOnly => Dates.Contains(type),
        bool => type.Equals("bit", StringComparison.OrdinalIgnoreCase),
        Guid => type.Equals("uniqueidentifier", StringComparison.OrdinalIgnoreCase) || Text.Contains(type),
        _ => true,
    };

    public static SimulationIssue Issue((string Code, string Message) problem, string cell) => new(problem.Code, IssueSeverity.Error, problem.Message, Cell: cell);
}

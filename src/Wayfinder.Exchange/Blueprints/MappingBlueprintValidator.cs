using System.Text.RegularExpressions;
using Wayfinder.Services;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>One problem with a blueprint: a stable code, where it is, and what to do about it.</summary>
public sealed record BlueprintDiagnostic(string Code, string Path, string Message);

/// <summary>
/// Checks a blueprint's structure before it runs: every problem in one pass, so an author (person
/// or agent) can fix them together. A blueprint with any diagnostic must not be simulated.
/// </summary>
public static class MappingBlueprintValidator
{
    public static IReadOnlyList<BlueprintDiagnostic> Validate(MappingBlueprint blueprint)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        var diagnostics = new List<BlueprintDiagnostic>();
        if (string.IsNullOrWhiteSpace(blueprint.Key))
        {
            diagnostics.Add(new("KEY_MISSING", "key", "Give the blueprint a key."));
        }

        if (blueprint.Version < 1)
        {
            diagnostics.Add(new("VERSION_INVALID", "version", "The version must be a whole number of 1 or more."));
        }

        if (blueprint.RecordSets.Count == 0)
        {
            diagnostics.Add(new("NO_RECORD_SETS", "recordSets", "Declare at least one record set."));
        }

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenSheets = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < blueprint.RecordSets.Count; i++)
        {
            var recordSet = blueprint.RecordSets[i];
            var path = $"recordSets[{i}]";
            ValidateIdentity(recordSet, path, seenKeys, seenSheets, diagnostics);
            ValidateColumns(blueprint, recordSet, path, diagnostics);
            ValidateParent(blueprint, i, path, diagnostics);
            ExpressionValidator.Validate(blueprint, recordSet, path, diagnostics);
        }

        return diagnostics;
    }

    private static void ValidateIdentity(
        RecordSetDefinition recordSet,
        string path,
        HashSet<string> seenKeys,
        HashSet<string> seenSheets,
        List<BlueprintDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(recordSet.Key))
        {
            diagnostics.Add(new("RECORD_SET_KEY_MISSING", $"{path}.key", "Give the record set a key."));
        }
        else if (!seenKeys.Add(recordSet.Key))
        {
            diagnostics.Add(new("DUPLICATE_RECORD_SET", $"{path}.key", $"Another record set is already called '{recordSet.Key}'."));
        }

        if (!seenSheets.Add(recordSet.Source.Sheet ?? ""))
        {
            diagnostics.Add(new("DUPLICATE_SOURCE_SHEET", $"{path}.source.sheet", "Another record set already reads this sheet."));
        }

        if (recordSet.Source.HeaderRow < 1)
        {
            diagnostics.Add(new("HEADER_ROW_INVALID", $"{path}.source.headerRow", "The header row is 1-based, so it must be 1 or more."));
        }

        if (recordSet.MinRows < 0 || recordSet.MaxRows < 0 || recordSet.MinRows > recordSet.MaxRows)
        {
            diagnostics.Add(new("ROW_BOUNDS_INVALID", path, "minRows and maxRows must be 0 or more, and minRows no more than maxRows."));
        }

        if (recordSet.RowKey is not null && recordSet.Columns.All(c => c.Key != recordSet.RowKey))
        {
            diagnostics.Add(new("UNKNOWN_ROW_KEY", $"{path}.rowKey", $"No column is called '{recordSet.RowKey}'."));
        }
    }

    private static void ValidateColumns(
        MappingBlueprint blueprint,
        RecordSetDefinition recordSet,
        string path,
        List<BlueprintDiagnostic> diagnostics)
    {
        if (recordSet.Columns.Count == 0)
        {
            diagnostics.Add(new("NO_COLUMNS", $"{path}.columns", "Declare at least one column."));
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var headers = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < recordSet.Columns.Count; i++)
        {
            var column = recordSet.Columns[i];
            var columnPath = $"{path}.columns[{i}]";
            if (string.IsNullOrWhiteSpace(column.Key))
            {
                diagnostics.Add(new("COLUMN_KEY_MISSING", $"{columnPath}.key", "Give the column a key."));
            }
            else if (!keys.Add(column.Key))
            {
                diagnostics.Add(new("DUPLICATE_COLUMN_KEY", $"{columnPath}.key", $"Another column is already called '{column.Key}'."));
            }

            if (string.IsNullOrWhiteSpace(column.Header))
            {
                diagnostics.Add(new("COLUMN_HEADER_MISSING", $"{columnPath}.header", "Say which source header this column reads."));
            }
            else if (!headers.Add(column.Header.Trim()))
            {
                diagnostics.Add(new("DUPLICATE_COLUMN_HEADER", $"{columnPath}.header", $"Another column already reads '{column.Header}'."));
            }

            ValidateColumnRules(blueprint, column, columnPath, diagnostics);
        }
    }

    private static void ValidateColumnRules(
        MappingBlueprint blueprint,
        ColumnDefinition column,
        string columnPath,
        List<BlueprintDiagnostic> diagnostics)
    {
        if (column.Type == ColumnType.Date && column.Formats.Count == 0)
        {
            diagnostics.Add(new("DATE_FORMATS_MISSING", $"{columnPath}.formats", "A date column must list the exact formats it accepts."));
        }

        if (column.Pattern is not null && !IsValidPattern(column.Pattern))
        {
            diagnostics.Add(new("INVALID_PATTERN", $"{columnPath}.pattern", "The pattern is not a valid regular expression."));
        }

        if (column.Lookup is not null && !blueprint.Lookups.ContainsKey(column.Lookup))
        {
            diagnostics.Add(new("UNKNOWN_LOOKUP", $"{columnPath}.lookup", $"No lookup is called '{column.Lookup}'."));
        }

        if (column.OnUnmapped == LookupFallback.Default && column.Default is null)
        {
            diagnostics.Add(new("DEFAULT_MISSING", $"{columnPath}.default", "onUnmapped is Default, so the column needs a default."));
        }
    }

    private static void ValidateParent(MappingBlueprint blueprint, int index, string path, List<BlueprintDiagnostic> diagnostics)
    {
        var recordSet = blueprint.RecordSets[index];
        if (recordSet.Parent is null)
        {
            return;
        }

        var parentIndex = blueprint.RecordSets.FindIndex(r => r.Key == recordSet.Parent.RecordSet);
        if (parentIndex < 0)
        {
            diagnostics.Add(new("UNKNOWN_PARENT", $"{path}.parent.recordSet", $"No record set is called '{recordSet.Parent.RecordSet}'."));
            return;
        }

        if (parentIndex >= index)
        {
            diagnostics.Add(new("PARENT_DECLARED_LATER", $"{path}.parent.recordSet", "Declare a parent record set before its children."));
        }

        if (blueprint.RecordSets[parentIndex].RowKey is null)
        {
            diagnostics.Add(new("PARENT_WITHOUT_ROW_KEY", $"{path}.parent.recordSet", $"'{recordSet.Parent.RecordSet}' needs a rowKey to be a parent."));
        }

        if (recordSet.Columns.All(c => c.Key != recordSet.Parent.On))
        {
            diagnostics.Add(new("UNKNOWN_PARENT_COLUMN", $"{path}.parent.on", $"No column is called '{recordSet.Parent.On}'."));
        }
    }

    private static bool IsValidPattern(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.None, RegexPolicy.Timeout);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

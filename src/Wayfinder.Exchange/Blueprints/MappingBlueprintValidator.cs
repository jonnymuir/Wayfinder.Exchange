using System.Text.RegularExpressions;
using Wayfinder.Services;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>One problem with a blueprint: a stable code, where it is, and what to do about it.</summary>
public sealed record BlueprintDiagnostic(string Code, string Path, string Message);

/// <summary>
/// Checks a blueprint's structure before it runs: every problem in one pass, so an author (person
/// or agent) can fix them together. A blueprint with any diagnostic must not be simulated.
/// </summary>
public static class MappingBlueprintValidator
{
    /// <param name="functions">The function packs the host installed; the built-in functions only when null.</param>
    public static IReadOnlyList<BlueprintDiagnostic> Validate(MappingBlueprint blueprint, CalculationFunctionRegistry? functions = null)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        return new ValidationPass(blueprint, functions ?? CalculationFunctionRegistry.Core).Run();
    }

    private sealed class ValidationPass(MappingBlueprint blueprint, CalculationFunctionRegistry functions)
    {
        private readonly Diagnostics _diagnostics = new();
        private readonly HashSet<string> _recordSetKeys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _sheets = new(StringComparer.Ordinal);

        public IReadOnlyList<BlueprintDiagnostic> Run()
        {
            _diagnostics.Flag(string.IsNullOrWhiteSpace(blueprint.Key), new("KEY_MISSING", "key", "Give the blueprint a key."));
            _diagnostics.Flag(blueprint.Version < 1, new("VERSION_INVALID", "version", "The version must be a whole number of 1 or more."));
            _diagnostics.Flag(blueprint.RecordSets.Count == 0, new("NO_RECORD_SETS", "recordSets", "Declare at least one record set."));
            ValidateRequires();
            var expressions = new ExpressionValidator(blueprint, functions, _diagnostics);
            for (var i = 0; i < blueprint.RecordSets.Count; i++)
            {
                var recordSet = blueprint.RecordSets[i];
                var path = $"recordSets[{i}]";
                ValidateIdentity(recordSet, path);
                ValidateColumns(recordSet, path);
                ValidateParent(i, path);
                expressions.Validate(recordSet, path);
            }

            return _diagnostics.All;
        }

        private void ValidateRequires()
        {
            for (var i = 0; i < blueprint.Requires.Count; i++)
            {
                var requirement = blueprint.Requires[i];
                var available = functions.Packs.TryGetValue(requirement.Pack, out var pack) ? $"version {pack.Version}" : "no such pack";
                _diagnostics.Flag(
                    pack?.Version != requirement.Version,
                    new("PACK_UNAVAILABLE", $"requires[{i}]", $"This blueprint requires version {requirement.Version} of the '{requirement.Pack}' function pack, but this host has {available}."));
            }
        }

        private void ValidateIdentity(RecordSetDefinition recordSet, string path)
        {
            _diagnostics.CheckName(
                recordSet.Key,
                _recordSetKeys,
                new("RECORD_SET_KEY_MISSING", $"{path}.key", "Give the record set a key."),
                new("DUPLICATE_RECORD_SET", $"{path}.key", $"Another record set is already called '{recordSet.Key}'."));
            _diagnostics.Flag(
                !_sheets.Add(recordSet.Source.Sheet ?? ""),
                new("DUPLICATE_SOURCE_SHEET", $"{path}.source.sheet", "Another record set already reads this sheet."));
            _diagnostics.Flag(
                recordSet.Source.HeaderRow < 1,
                new("HEADER_ROW_INVALID", $"{path}.source.headerRow", "The header row is 1-based, so it must be 1 or more."));
            _diagnostics.Flag(
                HasInvalidRowBounds(recordSet),
                new("ROW_BOUNDS_INVALID", path, "minRows and maxRows must be 0 or more, and minRows no more than maxRows."));
            _diagnostics.Flag(
                recordSet.RowKey is not null && !HasColumn(recordSet, recordSet.RowKey),
                new("UNKNOWN_ROW_KEY", $"{path}.rowKey", $"No column is called '{recordSet.RowKey}'."));
        }

        private void ValidateColumns(RecordSetDefinition recordSet, string path)
        {
            _diagnostics.Flag(recordSet.Columns.Count == 0, new("NO_COLUMNS", $"{path}.columns", "Declare at least one column."));
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var headers = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < recordSet.Columns.Count; i++)
            {
                var column = recordSet.Columns[i];
                var columnPath = $"{path}.columns[{i}]";
                _diagnostics.CheckName(
                    column.Key,
                    keys,
                    new("COLUMN_KEY_MISSING", $"{columnPath}.key", "Give the column a key."),
                    new("DUPLICATE_COLUMN_KEY", $"{columnPath}.key", $"Another column is already called '{column.Key}'."));
                _diagnostics.CheckName(
                    column.Header.Trim(),
                    headers,
                    new("COLUMN_HEADER_MISSING", $"{columnPath}.header", "Say which source header this column reads."),
                    new("DUPLICATE_COLUMN_HEADER", $"{columnPath}.header", $"Another column already reads '{column.Header}'."));
                ValidateColumnRules(column, columnPath);
            }
        }

        private void ValidateColumnRules(ColumnDefinition column, string columnPath)
        {
            _diagnostics.Flag(
                column.Type == ColumnType.Date && column.Formats.Count == 0,
                new("DATE_FORMATS_MISSING", $"{columnPath}.formats", "A date column must list the exact formats it accepts."));
            _diagnostics.Flag(
                column.Pattern is not null && !IsValidPattern(column.Pattern),
                new("INVALID_PATTERN", $"{columnPath}.pattern", "The pattern is not a valid regular expression."));
            _diagnostics.Flag(
                column.Lookup is not null && !blueprint.Lookups.ContainsKey(column.Lookup),
                new("UNKNOWN_LOOKUP", $"{columnPath}.lookup", $"No lookup is called '{column.Lookup}'."));
            _diagnostics.Flag(
                column.OnUnmapped == LookupFallback.Default && column.Default is null,
                new("DEFAULT_MISSING", $"{columnPath}.default", "onUnmapped is Default, so the column needs a default."));
        }

        private void ValidateParent(int index, string path)
        {
            var recordSet = blueprint.RecordSets[index];
            if (recordSet.Parent is not { } link)
            {
                return;
            }

            var parentIndex = blueprint.RecordSets.FindIndex(r => r.Key == link.RecordSet);
            if (parentIndex < 0)
            {
                _diagnostics.Add(new("UNKNOWN_PARENT", $"{path}.parent.recordSet", $"No record set is called '{link.RecordSet}'."));
                return;
            }

            _diagnostics.Flag(
                parentIndex >= index,
                new("PARENT_DECLARED_LATER", $"{path}.parent.recordSet", "Declare a parent record set before its children."));
            _diagnostics.Flag(
                blueprint.RecordSets[parentIndex].RowKey is null,
                new("PARENT_WITHOUT_ROW_KEY", $"{path}.parent.recordSet", $"'{link.RecordSet}' needs a rowKey to be a parent."));
            _diagnostics.Flag(
                !HasColumn(recordSet, link.On),
                new("UNKNOWN_PARENT_COLUMN", $"{path}.parent.on", $"No column is called '{link.On}'."));
        }

        private static bool HasColumn(RecordSetDefinition recordSet, string key) => recordSet.Columns.Exists(c => c.Key == key);

        private static bool HasInvalidRowBounds(RecordSetDefinition recordSet) =>
            recordSet.MinRows < 0 || recordSet.MaxRows < 0 || recordSet.MinRows > recordSet.MaxRows;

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
}

/// <summary>The diagnostics a validation pass has found so far.</summary>
internal sealed class Diagnostics
{
    private readonly List<BlueprintDiagnostic> _all = [];

    public IReadOnlyList<BlueprintDiagnostic> All => _all;

    public void Add(BlueprintDiagnostic diagnostic) => _all.Add(diagnostic);

    public void Flag(bool problem, BlueprintDiagnostic diagnostic)
    {
        if (problem)
        {
            _all.Add(diagnostic);
        }
    }

    /// <summary>Flags a name that is blank, or that <paramref name="seen"/> already holds; otherwise records it as seen.</summary>
    public void CheckName(string? name, HashSet<string> seen, BlueprintDiagnostic missing, BlueprintDiagnostic duplicate)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            _all.Add(missing);
        }
        else if (!seen.Add(name))
        {
            _all.Add(duplicate);
        }
    }
}

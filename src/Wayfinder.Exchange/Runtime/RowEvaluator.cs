using System.Text.RegularExpressions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;
using Wayfinder.Services;

namespace Wayfinder.Exchange.Runtime;

/// <summary>A row after its own columns are read: before linking to other rows.</summary>
internal sealed record EvaluatedRow(RawRow Source, OrderedDictionary<string, object?> Values, List<SimulationIssue> Issues);

/// <summary>
/// Reads one source row: each column is checked for blank, pattern and lookup, then typed. Each problem
/// becomes an issue pointing at the source cell, and the row carries on so that one pass reports everything
/// wrong with it.
/// </summary>
internal sealed class RowEvaluator(MappingBlueprint blueprint)
{
    public EvaluatedRow Evaluate(RecordSetDefinition recordSet, RecordSetLayout layout, RawRow row)
    {
        var values = new OrderedDictionary<string, object?>(StringComparer.Ordinal);
        var issues = new List<SimulationIssue>();
        foreach (var column in recordSet.Columns)
        {
            var cell = layout.CellFor(row, column.Key);
            var reference = CellReference.Of(layout.SheetName, row.RowNumber, layout.ColumnIndex(column.Key));
            values[column.Key] = MapColumn(cell, new CellSite(column, reference, cell?.Value, issues));
        }

        return new EvaluatedRow(row, values, issues);
    }

    /// <summary>Where a column's issues are reported: its column key, its source cell and the cell's raw text.</summary>
    private sealed class CellSite(ColumnDefinition column, string reference, string? raw, List<SimulationIssue> issues)
    {
        public ColumnDefinition Column => column;

        public string? Raw => raw;

        public void Error(string code, string message) => issues.Add(new SimulationIssue(code, IssueSeverity.Error, message, column.Key, reference, raw));

        public void Warning(string code, string message) => issues.Add(new SimulationIssue(code, IssueSeverity.Warning, message, column.Key, reference, raw));
    }

    private object? MapColumn(RawCell? cell, CellSite site)
    {
        if (cell is null || string.IsNullOrWhiteSpace(cell.Value))
        {
            if (site.Column.Required)
            {
                site.Error("REQUIRED_MISSING", "A value is required.");
            }

            return null;
        }

        if (!PassesCellChecks(cell, site) || Translate(site) is not { } translated)
        {
            return null;
        }

        var typed = ValueTyper.Convert(translated, site.Column);
        if (typed.ErrorCode is not null)
        {
            site.Error(typed.ErrorCode, typed.ErrorMessage!);
        }

        return typed.Value;
    }

    /// <summary>Checks a non-blank cell before translation: not an error value, and matching the column's pattern.</summary>
    private static bool PassesCellChecks(RawCell cell, CellSite site)
    {
        var raw = cell.Value;
        if (cell.IsError)
        {
            site.Error("CELL_ERROR", $"The cell holds the error {raw}.");
            return false;
        }

        if (cell.IsFormula)
        {
            site.Warning("FORMULA_VALUE", "The cell is a formula; its last calculated value was used.");
        }

        var pattern = site.Column.Pattern;
        if (pattern is not null && !Regex.IsMatch(raw, pattern, RegexOptions.None, RegexPolicy.Timeout))
        {
            site.Error("PATTERN_MISMATCH", $"Does not match the pattern {pattern}.");
            return false;
        }

        return true;
    }

    /// <summary>Translates a code through the column's lookup, if it has one. Null when the lookup does not hold it.</summary>
    private string? Translate(CellSite site)
    {
        var (column, raw) = (site.Column, site.Raw!);
        if (column.Lookup is null)
        {
            return raw;
        }

        if (blueprint.Lookups[column.Lookup].Values.TryGetValue(raw, out var mapped))
        {
            return mapped;
        }

        site.Error("UNMAPPED_CODE", $"'{raw}' is not in the {column.Lookup} lookup.");
        return null;
    }
}

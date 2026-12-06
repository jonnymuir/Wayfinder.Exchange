using System.Text.RegularExpressions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Sources;
using Wayfinder.Services;

namespace Wayfinder.Exchange.Runtime;

/// <summary>A row after its own columns, derived values and rules: before linking to other rows.</summary>
internal sealed record EvaluatedRow(
    RawRow Source,
    OrderedDictionary<string, object?> Values,
    List<SimulationIssue> Issues,
    bool FailsBatch,
    IReadOnlyDictionary<string, object?> Scope);

/// <summary>
/// Maps one source row: each column is checked for blank, pattern and lookup, then typed; derived
/// values are computed in order; then every rule is applied. Each problem becomes an issue pointing
/// at the source cell, and the row carries on so that one pass reports everything wrong with it.
/// </summary>
internal sealed class RowEvaluator(MappingBlueprint blueprint, ExpressionRunner expressions)
{
    public EvaluatedRow Evaluate(
        RecordSetDefinition recordSet,
        RecordSetLayout layout,
        RawRow row,
        Func<IReadOnlyDictionary<string, object?>, List<SimulationIssue>, IReadOnlyDictionary<string, object?>?> resolveParent)
    {
        var values = new OrderedDictionary<string, object?>(StringComparer.Ordinal);
        var issues = new List<SimulationIssue>();
        var failsBatch = false;
        foreach (var column in recordSet.Columns)
        {
            var cell = layout.CellFor(row, column.Key);
            var reference = CellReference.Of(layout.SheetName, row.RowNumber, layout.ColumnIndex(column.Key));
            var mapped = MapColumn(cell, new CellSite(column, reference, issues));
            failsBatch |= mapped.FailsBatch;
            values[column.Key] = mapped.Value;
        }

        var scope = BuildScope(values, resolveParent(values, issues));
        foreach (var derived in recordSet.Derived)
        {
            var outcome = expressions.Evaluate(derived.Expression, scope);
            AddExpressionError(outcome, derived.Key, issues);
            values[derived.Key] = outcome.Value;
            scope[derived.Key] = ExpressionRunner.ToScopeValue(outcome.Value);
        }

        foreach (var rule in recordSet.Rules)
        {
            ApplyRule(rule, scope, issues);
        }

        return new EvaluatedRow(row, values, issues, failsBatch, scope);
    }

    private readonly record struct Mapped(object? Value, bool FailsBatch);

    /// <summary>Where a column's issues are reported: its column key and source cell.</summary>
    private readonly record struct CellSite(ColumnDefinition Column, string Reference, List<SimulationIssue> Issues)
    {
        public void Report(string code, IssueSeverity severity, string message, string? raw) =>
            Issues.Add(new SimulationIssue(code, severity, message, Column.Key, Reference, raw));
    }

    private Mapped MapColumn(RawCell? cell, CellSite site)
    {
        if (cell is null || string.IsNullOrWhiteSpace(cell.Value))
        {
            return MapBlank(cell, site);
        }

        if (!PassesCellChecks(cell, site))
        {
            return new Mapped(null, false);
        }

        var (translated, failsBatch) = Translate(cell.Value, site);
        if (translated is null)
        {
            return new Mapped(null, failsBatch);
        }

        var typed = ValueTyper.Convert(translated, site.Column);
        if (typed.ErrorCode is not null)
        {
            site.Report(typed.ErrorCode, IssueSeverity.Error, typed.ErrorMessage!, cell.Value);
        }

        return new Mapped(typed.Value, failsBatch);
    }

    private static Mapped MapBlank(RawCell? cell, CellSite site)
    {
        if (site.Column.Required)
        {
            site.Report("REQUIRED_MISSING", IssueSeverity.Error, "A value is required.", cell?.Value);
        }

        return new Mapped(null, false);
    }

    /// <summary>Checks a non-blank cell before translation: not an error value, and matching the column's pattern.</summary>
    private static bool PassesCellChecks(RawCell cell, CellSite site)
    {
        var raw = cell.Value;
        if (cell.IsError)
        {
            site.Report("CELL_ERROR", IssueSeverity.Error, $"The cell holds the error {raw}.", raw);
            return false;
        }

        if (cell.IsFormula)
        {
            site.Report("FORMULA_VALUE", IssueSeverity.Warning, "The cell is a formula; its last calculated value was used.", raw);
        }

        var pattern = site.Column.Pattern;
        if (pattern is not null && !Regex.IsMatch(raw, pattern, RegexOptions.None, RegexPolicy.Timeout))
        {
            site.Report("PATTERN_MISMATCH", IssueSeverity.Error, $"Does not match the pattern {pattern}.", raw);
            return false;
        }

        return true;
    }

    /// <summary>Translates a code through the column's lookup, if it has one. A null value means the code could not pass.</summary>
    private (string? Value, bool FailsBatch) Translate(string raw, CellSite site)
    {
        var column = site.Column;
        if (column.Lookup is null)
        {
            return (raw, false);
        }

        if (blueprint.Lookups[column.Lookup].Values.TryGetValue(raw, out var mapped))
        {
            return (mapped, false);
        }

        var unmapped = $"'{raw}' is not in the {column.Lookup} lookup";
        switch (column.OnUnmapped)
        {
            case LookupFallback.Default:
                site.Report("LOOKUP_DEFAULTED", IssueSeverity.Warning, $"{unmapped}, so the default '{column.Default}' was used.", raw);
                return (column.Default, false);
            case LookupFallback.Fail:
                site.Report("UNMAPPED_CODE", IssueSeverity.Error, $"{unmapped}, and this lookup rejects the whole batch.", raw);
                return (null, true);
            default:
                site.Report("UNMAPPED_CODE", IssueSeverity.Error, $"{unmapped}.", raw);
                return (null, false);
        }
    }

    private void ApplyRule(RuleDefinition rule, Dictionary<string, object?> scope, List<SimulationIssue> issues)
    {
        var outcome = expressions.Evaluate(rule.Assert, scope);
        if (!outcome.Evaluated)
        {
            return;
        }

        if (outcome.Error is not null || outcome.Value is not bool)
        {
            var reason = outcome.Error ?? "The rule did not give true or false.";
            issues.Add(new SimulationIssue("EXPRESSION_FAILED", IssueSeverity.Error, $"Rule {rule.Code} could not be checked. {reason}"));
        }
        else if (!(bool)outcome.Value)
        {
            issues.Add(new SimulationIssue(rule.Code, rule.Severity, rule.Message));
        }
    }

    private static void AddExpressionError(ExpressionRunner.Outcome outcome, string key, List<SimulationIssue> issues)
    {
        if (outcome.Error is not null)
        {
            issues.Add(new SimulationIssue("EXPRESSION_FAILED", IssueSeverity.Error, $"{key} could not be calculated. {outcome.Error}", key));
        }
    }

    private static Dictionary<string, object?> BuildScope(OrderedDictionary<string, object?> values, IReadOnlyDictionary<string, object?>? parent)
    {
        var scope = values.ToDictionary(pair => pair.Key, pair => ExpressionRunner.ToScopeValue(pair.Value), StringComparer.Ordinal);
        if (parent is not null)
        {
            scope[ExpressionNames.Parent] = parent;
        }

        return scope;
    }
}

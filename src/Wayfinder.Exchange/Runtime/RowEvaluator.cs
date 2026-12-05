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
            var mapped = MapColumn(column, cell, reference, issues);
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

    private Mapped MapColumn(ColumnDefinition column, RawCell? cell, string reference, List<SimulationIssue> issues)
    {
        if (cell is null || string.IsNullOrWhiteSpace(cell.Value))
        {
            if (column.Required)
            {
                issues.Add(Issue("REQUIRED_MISSING", IssueSeverity.Error, "A value is required.", column, reference, cell?.Value));
            }

            return new Mapped(null, false);
        }

        var raw = cell.Value;
        if (cell.IsError)
        {
            issues.Add(Issue("CELL_ERROR", IssueSeverity.Error, $"The cell holds the error {raw}.", column, reference, raw));
            return new Mapped(null, false);
        }


        if (cell.IsFormula)
        {
            issues.Add(Issue("FORMULA_VALUE", IssueSeverity.Warning, "The cell is a formula; its last calculated value was used.", column, reference, raw));
        }

        if (column.Pattern is not null && !Regex.IsMatch(raw, column.Pattern, RegexOptions.None, RegexPolicy.Timeout))
        {
            issues.Add(Issue("PATTERN_MISMATCH", IssueSeverity.Error, $"Does not match the pattern {column.Pattern}.", column, reference, raw));
            return new Mapped(null, false);
        }

        var failsBatch = false;
        if (column.Lookup is not null)
        {
            (var translated, failsBatch) = Translate(column, raw, reference, issues);
            if (translated is null)
            {
                return new Mapped(null, failsBatch);
            }

            raw = translated;
        }

        var typed = ValueTyper.Convert(raw, column);
        if (typed.ErrorCode is not null)
        {
            issues.Add(Issue(typed.ErrorCode, IssueSeverity.Error, typed.ErrorMessage!, column, reference, cell.Value));
        }

        return new Mapped(typed.Value, failsBatch);
    }

    private (string? Value, bool FailsBatch) Translate(ColumnDefinition column, string raw, string reference, List<SimulationIssue> issues)
    {
        if (blueprint.Lookups[column.Lookup!].Values.TryGetValue(raw, out var mapped))
        {
            return (mapped, false);
        }

        var unmapped = $"'{raw}' is not in the {column.Lookup} lookup";
        switch (column.OnUnmapped)
        {
            case LookupFallback.Default:
                issues.Add(Issue("LOOKUP_DEFAULTED", IssueSeverity.Warning, $"{unmapped}, so the default '{column.Default}' was used.", column, reference, raw));
                return (column.Default, false);
            case LookupFallback.Fail:
                issues.Add(Issue("UNMAPPED_CODE", IssueSeverity.Error, $"{unmapped}, and this lookup rejects the whole batch.", column, reference, raw));
                return (null, true);
            default:
                issues.Add(Issue("UNMAPPED_CODE", IssueSeverity.Error, $"{unmapped}.", column, reference, raw));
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

    private static SimulationIssue Issue(string code, IssueSeverity severity, string message, ColumnDefinition column, string reference, string? raw) =>
        new(code, severity, message, column.Key, reference, raw);
}

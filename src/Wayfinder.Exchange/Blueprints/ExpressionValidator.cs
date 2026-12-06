using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>
/// Checks a record set's derived values and rules: each expression parses, and reads only names
/// in scope at that point (the row's columns, earlier derived values, and the parent's when the
/// record set has one).
/// </summary>
internal static class ExpressionValidator
{
    public static void Validate(MappingBlueprint blueprint, RecordSetDefinition recordSet, string path, Diagnostics diagnostics)
    {
        var scope = new HashSet<string>(recordSet.Columns.Select(c => c.Key).Concat(ParentNames(blueprint, recordSet)), StringComparer.Ordinal);
        for (var i = 0; i < recordSet.Derived.Count; i++)
        {
            ValidateDerived(recordSet.Derived[i], $"{path}.derived[{i}]", scope, diagnostics);
        }

        var codes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < recordSet.Rules.Count; i++)
        {
            var rule = recordSet.Rules[i];
            var rulePath = $"{path}.rules[{i}]";
            diagnostics.CheckName(
                rule.Code,
                codes,
                new("RULE_CODE_MISSING", $"{rulePath}.code", "Give the rule a reason code."),
                new("DUPLICATE_RULE_CODE", $"{rulePath}.code", $"Another rule already uses the code '{rule.Code}'."));
            CheckExpression(rule.Assert, $"{rulePath}.assert", scope, diagnostics);
        }
    }

    /// <summary>Checks one derived value against the names before it, then brings its own name into scope.</summary>
    private static void ValidateDerived(DerivedDefinition derived, string path, HashSet<string> scope, Diagnostics diagnostics)
    {
        CheckExpression(derived.Expression, $"{path}.expression", scope, diagnostics);
        var duplicate = new BlueprintDiagnostic("DUPLICATE_NAME", $"{path}.key", $"'{derived.Key}' is already a column, a derived value or reserved.");
        if (derived.Key == ExpressionNames.Parent)
        {
            diagnostics.Add(duplicate);
            return;
        }

        diagnostics.CheckName(derived.Key, scope, new("DERIVED_KEY_MISSING", $"{path}.key", "Give the derived value a key."), duplicate);
    }

    private static IEnumerable<string> ParentNames(MappingBlueprint blueprint, RecordSetDefinition recordSet)
    {
        var parent = recordSet.Parent is null ? null : blueprint.RecordSets.Find(r => r.Key == recordSet.Parent.RecordSet);
        if (parent is null)
        {
            return [];
        }

        return parent.Columns.Select(c => c.Key)
            .Concat(parent.Derived.Select(d => d.Key))
            .Select(key => $"{ExpressionNames.Parent}.{key}");
    }

    private static void CheckExpression(string expression, string path, HashSet<string> scope, Diagnostics diagnostics)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            diagnostics.Add(new("EXPRESSION_MISSING", path, "Write the expression."));
            return;
        }

        CalcNode node;
        try
        {
            node = CalculationExpressionParser.Parse(expression);
        }
        catch (CalculationException ex)
        {
            diagnostics.Add(new("INVALID_EXPRESSION", path, ex.Message));
            return;
        }

        foreach (var name in ExpressionNames.Collect(node).Where(name => !scope.Contains(name)))
        {
            diagnostics.Add(new("UNKNOWN_NAME", path, $"'{name}' is not a column, an earlier derived value or a parent value."));
        }
    }
}

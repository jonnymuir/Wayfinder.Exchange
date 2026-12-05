using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>
/// Checks a record set's derived values and rules: each expression parses, and reads only names
/// in scope at that point (the row's columns, earlier derived values, and the parent's when the
/// record set has one).
/// </summary>
internal static class ExpressionValidator
{
    public static void Validate(
        MappingBlueprint blueprint,
        RecordSetDefinition recordSet,
        string path,
        List<BlueprintDiagnostic> diagnostics)
    {
        var scope = new HashSet<string>(recordSet.Columns.Select(c => c.Key), StringComparer.Ordinal);
        foreach (var name in ParentNames(blueprint, recordSet))
        {
            scope.Add(name);
        }

        for (var i = 0; i < recordSet.Derived.Count; i++)
        {
            var derived = recordSet.Derived[i];
            var derivedPath = $"{path}.derived[{i}]";
            CheckExpression(derived.Expression, $"{derivedPath}.expression", scope, diagnostics);
            if (string.IsNullOrWhiteSpace(derived.Key))
            {
                diagnostics.Add(new("DERIVED_KEY_MISSING", $"{derivedPath}.key", "Give the derived value a key."));
            }
            else if (derived.Key == ExpressionNames.Parent || !scope.Add(derived.Key))
            {
                diagnostics.Add(new("DUPLICATE_NAME", $"{derivedPath}.key", $"'{derived.Key}' is already a column, a derived value or reserved."));
            }
        }

        var codes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < recordSet.Rules.Count; i++)
        {
            var rule = recordSet.Rules[i];
            var rulePath = $"{path}.rules[{i}]";
            if (string.IsNullOrWhiteSpace(rule.Code))
            {
                diagnostics.Add(new("RULE_CODE_MISSING", $"{rulePath}.code", "Give the rule a reason code."));
            }
            else if (!codes.Add(rule.Code))
            {
                diagnostics.Add(new("DUPLICATE_RULE_CODE", $"{rulePath}.code", $"Another rule already uses the code '{rule.Code}'."));
            }

            CheckExpression(rule.Assert, $"{rulePath}.assert", scope, diagnostics);
        }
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

    private static void CheckExpression(string expression, string path, HashSet<string> scope, List<BlueprintDiagnostic> diagnostics)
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

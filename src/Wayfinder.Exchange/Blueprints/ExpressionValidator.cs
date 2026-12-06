using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>
/// Checks a record set's derived values and rules: each expression parses, reads only names in scope
/// at that point (the row's columns, earlier derived values, and the parent's when the record set has
/// one), calls only functions this host has, calls a pack function only when the blueprint requires
/// its pack, and looks codes up only in the blueprint's own lookups.
/// </summary>
internal sealed class ExpressionValidator(MappingBlueprint blueprint, CalculationFunctionRegistry functions, Diagnostics diagnostics)
{
    private readonly HashSet<string> _known = new(functions.Catalog().Select(entry => entry.Name), StringComparer.Ordinal);
    private readonly HashSet<string> _required = new(blueprint.Requires.Select(requirement => requirement.Pack), StringComparer.Ordinal);

    public void Validate(RecordSetDefinition recordSet, string path)
    {
        var scope = new HashSet<string>(recordSet.Columns.Select(c => c.Key).Concat(ParentNames(recordSet)), StringComparer.Ordinal);
        for (var i = 0; i < recordSet.Derived.Count; i++)
        {
            ValidateDerived(recordSet.Derived[i], $"{path}.derived[{i}]", scope);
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
            CheckExpression(rule.Assert, $"{rulePath}.assert", scope);
        }
    }

    /// <summary>Checks one derived value against the names before it, then brings its own name into scope.</summary>
    private void ValidateDerived(DerivedDefinition derived, string path, HashSet<string> scope)
    {
        CheckExpression(derived.Expression, $"{path}.expression", scope);
        var duplicate = new BlueprintDiagnostic("DUPLICATE_NAME", $"{path}.key", $"'{derived.Key}' is already a column, a derived value or reserved.");
        if (derived.Key == ExpressionNames.Parent)
        {
            diagnostics.Add(duplicate);
            return;
        }

        diagnostics.CheckName(derived.Key, scope, new("DERIVED_KEY_MISSING", $"{path}.key", "Give the derived value a key."), duplicate);
    }

    private IEnumerable<string> ParentNames(RecordSetDefinition recordSet)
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

    private void CheckExpression(string expression, string path, HashSet<string> scope)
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

        foreach (var call in ExpressionNames.Calls(node))
        {
            CheckCall(call, path);
        }
    }

    private void CheckCall(CalcNode.FunctionCall call, string path)
    {
        var pack = PackOf(call);
        if (pack is not null && !_required.Contains(pack))
        {
            diagnostics.Add(new("PACK_NOT_REQUIRED", path, $"{call.Name}() comes from the '{pack}' function pack; list it under requires to call it."));
        }
        else if (IsUnknown(call))
        {
            diagnostics.Add(new("UNKNOWN_FUNCTION", path, $"There is no function called '{call.Name}' on this host."));
        }

        if (UnknownTable(call) is { } table)
        {
            diagnostics.Add(new("UNKNOWN_LOOKUP", path, $"No lookup is called '{table}'."));
        }
    }

    private static string? PackOf(CalcNode.FunctionCall call) =>
        call.Name.Contains('.', StringComparison.Ordinal) ? call.Name[..call.Name.IndexOf('.', StringComparison.Ordinal)] : null;

    /// <summary>Not a function on this host. A required pack the host lacks is PACK_UNAVAILABLE instead, so its functions are not reported twice.</summary>
    private bool IsUnknown(CalcNode.FunctionCall call) =>
        !_known.Contains(call.Name) && (PackOf(call) is not { } pack || functions.Packs.ContainsKey(pack));

    /// <summary>The table a <c>lookup()</c> names when the blueprint has no lookup by that name.</summary>
    private string? UnknownTable(CalcNode.FunctionCall call) =>
        call is { Name: "lookup", Args: [CalcNode.Identifier table, ..] } && !blueprint.Lookups.ContainsKey(table.Path) ? table.Path : null;
}

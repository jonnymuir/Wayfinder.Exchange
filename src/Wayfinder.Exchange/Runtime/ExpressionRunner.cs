using System.Globalization;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Evaluates a blueprint's derived values and rules with Wayfinder's calculation language.
///
/// Blank values propagate: if any name an expression reads is blank (or there is no parent row),
/// the expression is not evaluated. A derived value is then blank, and a rule is not applied,
/// because a blank value is the business of <c>required</c>, not of every rule that mentions it.
/// </summary>
internal sealed class ExpressionRunner
{
    private readonly CalculationEvaluator _evaluator = new();
    private readonly Dictionary<string, IReadOnlySet<string>> _names = new(StringComparer.Ordinal);

    public ExpressionRunner(MappingBlueprint blueprint)
    {
        var expressions = blueprint.RecordSets
            .SelectMany(r => r.Derived.Select(d => d.Expression).Concat(r.Rules.Select(rule => rule.Assert)));
        foreach (var expression in expressions.Distinct(StringComparer.Ordinal))
        {
            _names[expression] = ExpressionNames.Collect(CalculationExpressionParser.Parse(expression));
        }
    }

    public readonly record struct Outcome(bool Evaluated, object? Value, string? Error);

    public Outcome Evaluate(string expression, IReadOnlyDictionary<string, object?> scope)
    {
        if (_names[expression].Any(name => IsBlank(name, scope)))
        {
            return new Outcome(false, null, null);
        }

        try
        {
            return new Outcome(true, _evaluator.EvaluateExpression(expression, scope), null);
        }
        catch (CalculationException ex)
        {
            return new Outcome(true, null, ex.Message);
        }
    }

    /// <summary>The form a typed value takes in an expression's scope. Dates are ISO 8601 text until the language has a date kind.</summary>
    public static object? ToScopeValue(object? value) => value is DateOnly date
        ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        : value;

    private static bool IsBlank(string name, IReadOnlyDictionary<string, object?> scope)
    {
        object? current = scope;
        foreach (var segment in name.Split('.'))
        {
            if (current is not IReadOnlyDictionary<string, object?> group || !group.TryGetValue(segment, out current))
            {
                return true;
            }
        }

        return current is null;
    }
}

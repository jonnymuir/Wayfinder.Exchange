using Wayfinder.Exchange.Blueprints;
using Wayfinder.Models.ServiceDesign.Calculations;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Evaluates a blueprint's derived values and rules with Wayfinder's calculation language.
///
/// Blank values propagate: if any name an expression reads is blank (or there is no parent row),
/// the expression is not evaluated. A derived value is then blank, and a rule is not applied,
/// because a blank value is the business of <c>required</c>, not of every rule that mentions it.
/// An expression that calls <c>isBlank</c> or <c>coalesce</c> handles blanks itself, so it runs
/// with blank values as nothing; it is still skipped when a name cannot be found at all, such as a
/// parent value on a row with no parent.
/// </summary>
internal sealed class ExpressionRunner
{
    private readonly CalculationEvaluator _evaluator;
    private readonly ServiceBlueprintCalculationSet _context;
    private readonly Dictionary<string, Reads> _reads = new(StringComparer.Ordinal);

    /// <summary>The names an expression reads, and whether it handles a blank value itself.</summary>
    private readonly record struct Reads(IReadOnlySet<string> Names, bool HandlesBlanks);

    /// <param name="functions">The function packs the host installed; the built-in functions only when null.</param>
    /// <remarks>Any expression may be evaluated, not only the blueprint's: each is parsed once, the first time.</remarks>
    public ExpressionRunner(MappingBlueprint blueprint, CalculationFunctionRegistry? functions = null)
    {
        _evaluator = new CalculationEvaluator(functions);
        // The blueprint's lookups double as code tables, so an expression can call lookup(status, code).
        _context = new ServiceBlueprintCalculationSet
        {
            Tables = blueprint.Lookups.ToDictionary(
                pair => pair.Key, pair => new ServiceBlueprintCalculationTable { Codes = pair.Value.Values }, StringComparer.Ordinal),
            Requires = blueprint.Requires,
        };
    }

    /// <summary>What an expression reads, parsed the first time it is met.</summary>
    private Reads ReadsOf(string expression)
    {
        if (!_reads.TryGetValue(expression, out var reads))
        {
            var node = CalculationExpressionParser.Parse(expression);
            reads = _reads[expression] = new Reads(
                ExpressionNames.Collect(node),
                ExpressionNames.Calls(node).Any(call => call.Name is "isBlank" or "coalesce"));
        }

        return reads;
    }

    public readonly record struct Outcome(bool Evaluated, object? Value, string? Error);

    public Outcome Evaluate(string expression, IReadOnlyDictionary<string, object?> scope)
    {
        var reads = ReadsOf(expression);
        if (reads.Names.Any(name => Skips(name, scope, reads.HandlesBlanks)))
        {
            return new Outcome(false, null, null);
        }

        try
        {
            return new Outcome(true, _evaluator.EvaluateExpression(expression, scope, _context), null);
        }
        catch (CalculationException ex)
        {
            return new Outcome(true, null, ex.Message);
        }
    }

    /// <summary>Whether a name stops the expression running: it cannot be found, or it is blank and the expression does not handle blanks.</summary>
    private static bool Skips(string name, IReadOnlyDictionary<string, object?> scope, bool handlesBlanks)
    {
        object? current = scope;
        foreach (var segment in name.Split('.'))
        {
            if (current is not IReadOnlyDictionary<string, object?> group || !group.TryGetValue(segment, out current))
            {
                return true;
            }
        }

        return current is null && !handlesBlanks;
    }
}

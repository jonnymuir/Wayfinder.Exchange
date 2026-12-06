using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>The names a calculation expression reads, found by walking its parsed tree.</summary>
public static class ExpressionNames
{
    /// <summary>The scope key under which a child row's expressions see their parent row's values.</summary>
    public const string Parent = "parent";

    public static IReadOnlySet<string> Collect(CalcNode node)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        Walk(node, names);
        return names;
    }

    /// <summary>Every function call in an expression, outermost first.</summary>
    public static IEnumerable<CalcNode.FunctionCall> Calls(CalcNode node) => node switch
    {
        CalcNode.FunctionCall call => call.Args.SelectMany(Calls).Prepend(call),
        CalcNode.Unary unary => Calls(unary.Operand),
        CalcNode.Binary binary => Calls(binary.Left).Concat(Calls(binary.Right)),
        _ => [],
    };

    private static void Walk(CalcNode node, SortedSet<string> names)
    {
        switch (node)
        {
            case CalcNode.Identifier identifier:
                names.Add(identifier.Path);
                break;
            case CalcNode.Unary unary:
                Walk(unary.Operand, names);
                break;
            case CalcNode.Binary binary:
                Walk(binary.Left, names);
                Walk(binary.Right, names);
                break;
            case CalcNode.FunctionCall call:
                // lookup(table, key) names a table, not a value, in its first argument.
                foreach (var arg in call.Name == "lookup" ? call.Args.Skip(1) : call.Args)
                {
                    Walk(arg, names);
                }

                break;
        }
    }
}

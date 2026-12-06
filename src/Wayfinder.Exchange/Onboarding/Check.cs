using Wayfinder.Exchange.Blueprints;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>One validation check: when <see cref="Fails"/>, the workspace has the problem.</summary>
internal readonly record struct Check(bool Fails, string Code, string Path, string Message)
{
    public static IReadOnlyList<BlueprintDiagnostic> Failures(IEnumerable<Check> checks) =>
        [.. checks.Where(check => check.Fails).Select(check => new BlueprintDiagnostic(check.Code, check.Path, check.Message))];

    /// <summary>The names an expression reads, or null when it does not parse.</summary>
    public static IReadOnlySet<string>? NamesIn(string expression)
    {
        try
        {
            return ExpressionNames.Collect(CalculationExpressionParser.Parse(expression));
        }
        catch (CalculationException)
        {
            return null;
        }
    }

    /// <summary>The checks for an expression: it parses, and reads only names in <paramref name="known"/>.</summary>
    public static IEnumerable<Check> Expression(string expression, IReadOnlySet<string> known, string path, string invalidCode, string unknownCode)
    {
        var names = NamesIn(expression);
        var unknown = names?.Where(name => !known.Contains(name)).ToList() ?? [];
        return
        [
            new(names is null, invalidCode, path, $"'{expression}' is not a valid calculation expression."),
            new(unknown.Count > 0, unknownCode, path, $"'{expression}' reads {string.Join(", ", unknown)}, which it cannot see here."),
        ];
    }
}

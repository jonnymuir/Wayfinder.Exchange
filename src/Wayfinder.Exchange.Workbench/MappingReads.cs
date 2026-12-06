using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Workbench;

/// <summary>What a mapping reads from the extract: the names each expression reads, and which source columns anything reads at all.</summary>
internal static class MappingReads
{
    /// <summary>The names an expression reads, or none when it does not parse.</summary>
    public static IReadOnlyList<string> Of(string expression, OnboardingMapping mapping)
    {
        if (TargetReferences.IsReference(expression, mapping.Targets, out _, out var by))
        {
            return [by];
        }

        try
        {
            return [.. ExpressionNames.Collect(CalculationExpressionParser.Parse(expression))];
        }
        catch (CalculationException)
        {
            return [];
        }
    }

    /// <summary>Every source column something in the mapping reads, as <c>file.column</c>.</summary>
    public static HashSet<string> UsedColumns(SourceProfile profile, OnboardingMapping mapping)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in mapping.Targets.Values)
        {
            var expressions = table.Columns.Values.Concat(table.Id?.Expression is { } id ? [id] : []);
            foreach (var name in expressions.SelectMany(e => Of(e, mapping)))
            {
                used.Add(name.Contains('.', StringComparison.Ordinal) ? name : $"{table.From}.{name}");
            }

            used.Add($"{table.From}.{profile.Files.GetValueOrDefault(table.From)?.Key}");
        }

        foreach (var (file, format) in profile.Files)
        {
            used.UnionWith(format.BelongsTo.Values.Select(column => $"{file}.{column}"));
        }

        return used;
    }
}

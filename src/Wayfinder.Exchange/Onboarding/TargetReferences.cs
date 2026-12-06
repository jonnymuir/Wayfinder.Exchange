using System.Text.RegularExpressions;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// A column written as <c>people(memberNo)</c> is a reference: the id of the row the <c>people</c> table made
/// from the source row whose key is this row's <c>memberNo</c>. References decide the order tables are filled.
/// </summary>
public static partial class TargetReferences
{
    [GeneratedRegex(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\(\s*([A-Za-z_][A-Za-z0-9_]*)\s*\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>Whether a column's whole expression is a reference to another target table's row.</summary>
    public static bool IsReference(string expression, IReadOnlyDictionary<string, TargetTable> targets, out string table, out string column)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(targets);
        var match = Pattern().Match(expression);
        (table, column) = (match.Groups[1].Value, match.Groups[2].Value);
        return match.Success && targets.ContainsKey(table);
    }

    /// <summary>The tables a table's columns reference.</summary>
    public static IEnumerable<string> Of(TargetTable table, IReadOnlyDictionary<string, TargetTable> targets) =>
        (table ?? throw new ArgumentNullException(nameof(table))).Columns.Values.Select(e => IsReference(e, targets, out var other, out _) ? other : null).OfType<string>();

    /// <summary>Table names, each after every table it references, otherwise in the order written.</summary>
    public static IReadOnlyList<string> Order(IReadOnlyDictionary<string, TargetTable> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var ordered = new List<string>();
        void Visit(string name, int depth)
        {
            if (ordered.Contains(name) || depth > targets.Count)
            {
                return;
            }

            foreach (var referenced in Of(targets[name], targets).Where(other => other != name))
            {
                Visit(referenced, depth + 1);
            }

            if (!ordered.Contains(name))
            {
                ordered.Add(name);
            }
        }

        foreach (var name in targets.Keys)
        {
            Visit(name, 0);
        }

        return ordered;
    }

    /// <summary>Whether the tables reference each other in a circle.</summary>
    public static bool HaveCycle(IReadOnlyDictionary<string, TargetTable> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        bool Visit(string name)
        {
            if (state.TryGetValue(name, out var seen))
            {
                return seen == 1;
            }

            state[name] = 1;
            var cycle = Of(targets[name], targets).Any(Visit);
            state[name] = 2;
            return cycle;
        }

        return targets.Keys.Any(Visit);
    }
}

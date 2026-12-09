namespace Wayfinder.Exchange.Cli;

/// <summary>A command's options: each named once, a valued option followed by its value, a flag alone.</summary>
internal static class CommandOptions
{
    /// <returns>Each option given, with its value (null for a flag), or null when the arguments are not the command's options.</returns>
    public static Dictionary<string, string?>? Parse(IReadOnlyList<string> args, IReadOnlyCollection<string> valued, IReadOnlyCollection<string> flags)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            var name = args[i];
            if (values.ContainsKey(name))
            {
                return null;
            }

            if (flags.Contains(name))
            {
                values[name] = null;
            }
            else if (valued.Contains(name) && i + 1 < args.Count)
            {
                values[name] = args[++i];
            }
            else
            {
                return null;
            }
        }

        return values;
    }
}

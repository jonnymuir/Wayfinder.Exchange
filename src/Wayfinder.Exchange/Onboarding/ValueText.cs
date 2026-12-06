using System.Globalization;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A value as a run's results write it: dates as yyyy-MM-dd, booleans as true or false, numbers and GUIDs invariantly.</summary>
public static class ValueText
{
    public static string? Of(object? value) => value switch
    {
        null => null,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}

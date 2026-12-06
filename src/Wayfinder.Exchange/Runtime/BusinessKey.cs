using System.Globalization;

namespace Wayfinder.Exchange.Runtime;

/// <summary>A business key as text, the same for a key typed as a number, a date or text, so keys compare across rows and batches.</summary>
public static class BusinessKey
{
    public static string? Text(object? value) => value switch
    {
        null => null,
        decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}

using System.Globalization;
using System.Text.RegularExpressions;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Turns one raw source value into a typed value, or says exactly why it cannot. Nothing is
/// guessed: a value either matches its declared type and format exactly, or it is an error.
/// Surrounding whitespace is ignored for non-text types; text is kept exactly as it is.
/// </summary>
internal static partial class ValueTyper
{
    public const string ExcelSerialFormat = "excel-serial";

    // Day 61 is 1 March 1900. Earlier serials straddle the workbook format's fictitious
    // 29 February 1900, so they cannot be converted exactly and are refused.
    private const int FirstExactExcelSerial = 61;
    private static readonly DateOnly ExcelEpoch = new(1899, 12, 30);

    public readonly record struct Typed(object? Value, string? ErrorCode, string? ErrorMessage)
    {
        public static Typed Ok(object? value) => new(value, null, null);

        public static Typed Fail(string code, string message) => new(null, code, message);
    }

    public static Typed Convert(string raw, ColumnDefinition column) => column.Type switch
    {
        ColumnType.Text => Typed.Ok(raw),
        ColumnType.Integer => ToInteger(raw.Trim()),
        ColumnType.Decimal => ToDecimal(raw.Trim()),
        ColumnType.Boolean => ToBoolean(raw.Trim()),
        ColumnType.Date => ToDate(raw.Trim(), column.Formats),
        _ => Typed.Fail("UNKNOWN_TYPE", $"'{column.Type}' is not a column type."),
    };

    private static Typed ToInteger(string raw) =>
        IntegerPattern().IsMatch(raw) && decimal.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? Typed.Ok(value)
            : Typed.Fail("INVALID_INTEGER", "Expected a whole number written with digits only, such as 42 or -7.");

    private static Typed ToDecimal(string raw) =>
        DecimalPattern().IsMatch(raw) && decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? Typed.Ok(value)
            : Typed.Fail("INVALID_DECIMAL", "Expected a number with no thousands separators or symbols, such as 1234.56.");

    private static Typed ToBoolean(string raw)
    {
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
        {
            return Typed.Ok(true);
        }

        return string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)
            ? Typed.Ok(false)
            : Typed.Fail("INVALID_BOOLEAN", "Expected true or false. Map other codes, such as Y and N, with a lookup.");
    }

    private static Typed ToDate(string raw, IReadOnlyList<string> formats)
    {
        var matches = formats
            .Select(format => ParseDate(raw, format))
            .OfType<DateOnly>()
            .Distinct()
            .ToList();

        return matches.Count switch
        {
            1 => Typed.Ok(matches[0]),
            0 => Typed.Fail("INVALID_DATE", $"Expected a date in one of these formats: {string.Join(", ", formats)}."),
            _ => Typed.Fail(
                "AMBIGUOUS_DATE",
                $"Reads as more than one date ({string.Join(", ", matches.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))}) under the declared formats."),
        };
    }

    private static DateOnly? ParseDate(string raw, string format)
    {
        if (format != ExcelSerialFormat)
        {
            return DateOnly.TryParseExact(raw, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
        }

        return IntegerPattern().IsMatch(raw)
            && int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var serial)
            && serial >= FirstExactExcelSerial
            && serial <= 2_958_465
                ? ExcelEpoch.AddDays(serial)
                : null;
    }

    [GeneratedRegex(@"^-?[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?([eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();
}

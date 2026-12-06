namespace Wayfinder.Exchange.Profiling;

/// <summary>
/// Hides a value but keeps its shape: each digit becomes 9, each upper-case letter A, each lower-case
/// letter a, and everything else stays. <c>QQ123456A</c> becomes <c>AA999999A</c> and <c>31/03/2026</c>
/// becomes <c>99/99/9999</c>, enough to write a pattern or a date format without seeing anyone's data.
/// </summary>
public static class ValueMask
{
    public static string Mask(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return string.Create(value.Length, value, (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = Shape(source[i]);
            }
        });
    }

    private static char Shape(char c) => c switch
    {
        _ when char.IsDigit(c) => '9',
        _ when char.IsUpper(c) => 'A',
        _ when char.IsLetter(c) => 'a',
        _ => c,
    };
}

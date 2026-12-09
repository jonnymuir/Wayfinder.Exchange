using System.Reflection;

namespace Wayfinder.Exchange;

/// <summary>
/// The version of Wayfinder Exchange that is running. A workspace pins the version it was proved on, a run
/// refuses any other, and every run record names it: the same files and extract give the same result only on
/// the same engine.
/// </summary>
public static class ExchangeVersion
{
    /// <summary>The version, such as <c>0.1.0</c>, without the build's commit.</summary>
    public static string Current { get; } = Of(typeof(ExchangeVersion).Assembly);

    private static string Of(Assembly assembly)
    {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var metadata = version.IndexOf('+', StringComparison.Ordinal);
        return metadata < 0 ? version : version[..metadata];
    }
}

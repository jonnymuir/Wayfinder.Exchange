namespace Wayfinder.Exchange.SqlServer;

/// <summary>Quotes identifiers. Names come from the host's bindings, never from a file, and are still always quoted.</summary>
internal static class SqlNames
{
    /// <summary><c>dbo.members</c> becomes <c>[dbo].[members]</c>.</summary>
    public static string Table(string name) => string.Join(".", name.Split('.').Select(Column));

    public static string Column(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    public static string Columns(IEnumerable<string> names, string? alias = null) =>
        string.Join(", ", names.Select(name => alias is null ? Column(name) : $"{alias}.{Column(name)}"));

    /// <summary><c>s.[a] = t.[a] AND s.[b] = t.[b]</c>.</summary>
    public static string Match(IEnumerable<string> names, string left, string right) =>
        string.Join(" AND ", names.Select(name => $"{left}.{Column(name)} = {right}.{Column(name)}"));
}

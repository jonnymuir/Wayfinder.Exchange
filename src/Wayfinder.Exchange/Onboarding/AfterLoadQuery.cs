namespace Wayfinder.Exchange.Onboarding;

/// <summary>What an after-load check's query may be: one statement that starts with SELECT or WITH. A host also runs it inside a savepoint that is always rolled back.</summary>
internal static class AfterLoadQuery
{
    public static bool Reads(string sql)
    {
        var text = sql.Trim();
        var reads = text.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase) || text.StartsWith("WITH ", StringComparison.OrdinalIgnoreCase);
        return reads && !text.TrimEnd(';').Contains(';', StringComparison.Ordinal);
    }
}

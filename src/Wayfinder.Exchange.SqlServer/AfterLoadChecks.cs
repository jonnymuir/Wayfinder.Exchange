using System.Globalization;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Runs an onboarding's after-load queries against the tables as the load left them, inside the load's
/// transaction. Each runs inside a savepoint that is always rolled back, so a query can read what the load
/// wrote but never change it, whoever wrote the query.
/// </summary>
internal static class AfterLoadChecks
{
    public static IReadOnlyList<AfterLoadOutcome> Run(SqlConnection connection, SqlTransaction transaction, IEnumerable<AfterLoadCheck> checks) =>
        [.. checks.Select(check => Run(connection, transaction, check))];

    private static AfterLoadOutcome Run(SqlConnection connection, SqlTransaction transaction, AfterLoadCheck check)
    {
        Execute(connection, transaction, "SAVE TRANSACTION after_load");
        try
        {
            using var command = new SqlCommand(check.Sql, connection, transaction);
            var actual = command.ExecuteScalar() is { } value and not DBNull ? Convert.ToDecimal(value, CultureInfo.InvariantCulture) : (decimal?)null;
            return new AfterLoadOutcome(check.Name, check.Expect, actual, actual == check.Expect);
        }
        catch (Exception ex) when (ex is SqlException or InvalidCastException or FormatException)
        {
            return new AfterLoadOutcome(check.Name, check.Expect, null, false, ex.Message);
        }
        finally
        {
            Execute(connection, transaction, "ROLLBACK TRANSACTION after_load");
        }
    }

    private static void Execute(SqlConnection connection, SqlTransaction transaction, string sql)
    {
        using var command = new SqlCommand(sql, connection, transaction);
        command.ExecuteNonQuery();
    }
}

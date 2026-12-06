using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Reads the new system's tables from its database: each column's type, its length in characters for
/// text, whether it accepts null, has a default, or is an identity. A table that does not exist is left
/// out, so checking the mapping reports it.
/// </summary>
public static class SqlServerSchemaReader
{
    private const string Query = """
        SELECT c.name, t.name, c.max_length, c.is_nullable, CAST(CASE WHEN c.default_object_id <> 0 THEN 1 ELSE 0 END AS bit), c.is_identity
        FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
        WHERE c.object_id = OBJECT_ID(@table)
        ORDER BY c.column_id
        """;

    public static DatabaseSchema Read(string connectionString, IEnumerable<string> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        return new DatabaseSchema([.. tables.Select(table => new SchemaTable(table, Columns(connection, table))).Where(table => table.Columns.Count > 0)]);
    }

    private static List<SchemaColumn> Columns(SqlConnection connection, string table)
    {
        using var command = new SqlCommand(Query, connection);
        command.Parameters.AddWithValue("@table", SqlNames.Table(table));
        using var reader = command.ExecuteReader();
        var columns = new List<SchemaColumn>();
        while (reader.Read())
        {
            var type = reader.GetString(1);
            columns.Add(new SchemaColumn(reader.GetString(0), type, Length(type, reader.GetInt16(2)), reader.GetBoolean(3), reader.GetBoolean(4), reader.GetBoolean(5)));
        }

        return columns;
    }

    /// <summary>A text column's length in characters (-1 for max); null for anything else.</summary>
    private static int? Length(string type, short bytes) => type switch
    {
        "nchar" or "nvarchar" => bytes == -1 ? -1 : bytes / 2,
        "char" or "varchar" => bytes,
        _ => null,
    };
}

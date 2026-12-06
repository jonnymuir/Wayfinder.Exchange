using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// The bound tables as an author sees them, read from the database: each column's name, its SQL type,
/// and whether it must have a value (not nullable, no default, not an identity).
/// </summary>
public sealed class SqlServerTargetSchema(SqlServerTargetOptions options) : ITargetSchemaProvider
{
    private const string Query = """
        SELECT c.TABLE_SCHEMA + '.' + c.TABLE_NAME, c.COLUMN_NAME, c.DATA_TYPE, c.CHARACTER_MAXIMUM_LENGTH, c.NUMERIC_PRECISION, c.NUMERIC_SCALE,
               CAST(CASE WHEN c.IS_NULLABLE = 'NO' AND c.COLUMN_DEFAULT IS NULL
                    AND COLUMNPROPERTY(OBJECT_ID(QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)), c.COLUMN_NAME, 'IsIdentity') = 0 THEN 1 ELSE 0 END AS bit)
        FROM INFORMATION_SCHEMA.COLUMNS c
        WHERE OBJECT_ID(QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)) = OBJECT_ID(@table)
        ORDER BY c.ORDINAL_POSITION
        """;

    public async Task<IReadOnlyList<TargetTable>> GetTablesAsync(CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await using var connection = new SqlConnection(options.ConnectionString);
        await connection.OpenAsync(ct);
        var tables = new List<TargetTable>();
        foreach (var binding in options.Bindings)
        {
            tables.Add(new TargetTable(binding.Table, await ColumnsAsync(connection, binding.Table, ct), $"Record set '{binding.RecordSet}'."));
        }

        return tables;
    }

    private static async Task<IReadOnlyList<TargetColumn>> ColumnsAsync(SqlConnection connection, string table, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = Query;
        command.Parameters.AddWithValue("@table", SqlNames.Table(table));
        await using var reader = await command.ExecuteReaderAsync(ct);
        var columns = new List<TargetColumn>();
        while (await reader.ReadAsync(ct))
        {
            columns.Add(new TargetColumn(reader.GetString(1), TypeName(reader), reader.GetBoolean(6)));
        }

        return columns;
    }

    private static string TypeName(SqlDataReader reader)
    {
        var type = reader.GetString(2);
        return type switch
        {
            "decimal" or "numeric" => $"{type}({reader.GetByte(4)},{reader.GetInt32(5)})",
            _ when !reader.IsDBNull(3) => $"{type}({(reader.GetInt32(3) == -1 ? "max" : reader.GetInt32(3))})",
            _ => type,
        };
    }
}

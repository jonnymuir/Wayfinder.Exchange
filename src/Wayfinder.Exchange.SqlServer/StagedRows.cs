using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Copies planned records into a staging table, a batch at a time, so a table of any size is never held:
/// each column key's value under its database column, and with each row its position, key, source row and
/// corrections for the audit. A foreign key's value is staged as text, to be looked up in the database once
/// every row is staged.
/// </summary>
internal static class StagedRows
{
    public const string RowColumn = "__row";
    public const string KeyColumn = "__key";
    public const string SourceColumn = "__source";
    public const string CorrectionsColumn = "__corrections";

    /// <summary>How many rows are copied to the database at a time.</summary>
    internal static int BatchSize { get; set; } = 50_000;

    /// <summary>A database column a staged row carries, the column key its value comes from, and where its text is staged if it is a foreign key.</summary>
    internal readonly record struct StagedColumn(string Database, string? Key, string? ForeignKeyText);

    /// <summary>Every column a staged row carries, worked out once for a record set rather than for each row.</summary>
    internal static IReadOnlyList<StagedColumn> Columns(SqlTableBinding binding)
    {
        var keys = binding.Columns.GroupBy(pair => pair.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
        var foreignKeys = 0;
        return [.. binding.WrittenColumns.Select(column => new StagedColumn(
            column, keys.GetValueOrDefault(column), binding.ForeignKeys.ContainsKey(column) ? $"__fk{foreignKeys++}" : null))];
    }

    /// <returns>How many rows were staged.</returns>
    public static int Copy(SqlConnection connection, SqlTransaction transaction, SqlTableBinding binding, IEnumerable<PlannedRecord> records, string stage)
    {
        var columns = Columns(binding);
        using var table = NewTable(columns);
        var row = 0;
        foreach (var record in records)
        {
            table.Rows.Add(Row(columns, row++, record));
            if (table.Rows.Count >= BatchSize)
            {
                Write(connection, transaction, table, stage);
                table.Clear();
            }
        }

        if (table.Rows.Count > 0)
        {
            Write(connection, transaction, table, stage);
        }

        return row;
    }

    private static void Write(SqlConnection connection, SqlTransaction transaction, DataTable rows, string destination)
    {
        using var copy = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepNulls, transaction) { DestinationTableName = destination, BulkCopyTimeout = 0 };
        foreach (DataColumn column in rows.Columns)
        {
            copy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }

        copy.WriteToServer(rows);
    }

    private static DataTable NewTable(IReadOnlyList<StagedColumn> columns)
    {
        var table = new DataTable { Locale = CultureInfo.InvariantCulture };
        table.Columns.Add(RowColumn, typeof(int));
        table.Columns.Add(KeyColumn, typeof(string));
        table.Columns.Add(SourceColumn, typeof(string));
        table.Columns.Add(CorrectionsColumn, typeof(string));
        foreach (var column in columns)
        {
            table.Columns.Add(column.Database, typeof(object));
            if (column.ForeignKeyText is { } text)
            {
                table.Columns.Add(text, typeof(string));
            }
        }

        return table;
    }

    private static object?[] Row(IReadOnlyList<StagedColumn> columns, int row, PlannedRecord record)
    {
        var values = new List<object?> { row, record.Key, record.SourceRow, JsonSerializer.Serialize(record.Corrections) };
        foreach (var column in columns)
        {
            var value = Value(record, column);
            if (column.ForeignKeyText is null)
            {
                values.Add(ToDatabase(value));
            }
            else
            {
                values.Add(DBNull.Value);
                values.Add(RawText(value) ?? (object)DBNull.Value);
            }
        }

        return [.. values];
    }

    /// <summary>A database column's mapped value for a record.</summary>
    private static object? Value(PlannedRecord record, StagedColumn column) => record.Values.GetValueOrDefault(column.Key!);

    private static string? RawText(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static object ToDatabase(object? value) => value switch
    {
        null => DBNull.Value,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        _ => value,
    };
}

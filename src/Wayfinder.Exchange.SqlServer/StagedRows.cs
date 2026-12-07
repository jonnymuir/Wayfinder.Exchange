using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Copies planned records into a staging table, a batch at a time, so a record set of any size is never
/// held: each column key's value under its database column, a child's parent key and position split out,
/// and with each row its position, key, source row and corrections for the audit. A foreign key's value is
/// staged as text, to be looked up in the database once every row is staged.
/// </summary>
internal static class StagedRows
{
    public const string RowColumn = "__row";
    public const string KeyColumn = "__key";
    public const string SourceColumn = "__source";
    public const string CorrectionsColumn = "__corrections";

    /// <summary>How many rows are copied to the database at a time.</summary>
    internal static int BatchSize { get; set; } = 50_000;

    /// <summary>A database column a staged row carries, the column key its value comes from if it is a mapped value, and where its text is staged if it is a foreign key.</summary>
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
            table.Rows.Add(Row(binding, columns, row++, record));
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

    public static void Write(SqlConnection connection, SqlTransaction transaction, DataTable rows, string destination)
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

    private static object?[] Row(SqlTableBinding binding, IReadOnlyList<StagedColumn> columns, int row, PlannedRecord record)
    {
        var values = new List<object?> { row, record.Key, record.SourceRow, JsonSerializer.Serialize(record.Corrections) };
        foreach (var column in columns)
        {
            var value = Value(binding, record, column);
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

    /// <summary>The ids for the given keys in a foreign key's table: key text to id.</summary>
    public static Dictionary<string, object> Lookup(SqlConnection connection, SqlTransaction transaction, SqlForeignKey key, IEnumerable<string?> values)
    {
        var found = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var chunk in values.OfType<string>().Distinct(StringComparer.Ordinal).Chunk(1000))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 0;
            var names = chunk.Select((value, i) => command.Parameters.AddWithValue($"@p{i}", value).ParameterName);
            command.CommandText =
                $"SELECT CONVERT(nvarchar(4000), {SqlNames.Column(key.MatchColumn)}), {SqlNames.Column(key.IdColumn)} FROM {SqlNames.Table(key.Table)} " +
                $"WHERE CONVERT(nvarchar(4000), {SqlNames.Column(key.MatchColumn)}) IN ({string.Join(", ", names)})";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                found[reader.GetString(0)] = reader.GetValue(1);
            }
        }

        return found;
    }

    /// <summary>A database column's value for a record: a mapped value, or for a child its parent key or position.</summary>
    public static object? Value(SqlTableBinding binding, PlannedRecord record, StagedColumn column)
    {
        if (binding.IsChild && (column.Database == binding.ParentColumn || column.Database == binding.SequenceColumn))
        {
            var slash = record.Key.LastIndexOf('/');
            return column.Database == binding.ParentColumn
                ? record.Key[..slash]
                : int.Parse(record.Key[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
        }

        return record.Values.GetValueOrDefault(column.Key!);
    }

    private static string? RawText(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static object ToDatabase(object? value) => value switch
    {
        null => DBNull.Value,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        _ => value,
    };
}

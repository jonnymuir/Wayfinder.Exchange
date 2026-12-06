using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Turns planned records into rows for the staging table: each column key's value under its database
/// column, a child's parent key and position split out, and foreign keys looked up. A record whose
/// foreign key cannot be found is left out and reported, so nothing is ever written as a null instead.
/// </summary>
internal static class StagedRows
{
    public const string RowColumn = "__row";
    private const int LookupChunk = 1000;

    public static DataTable Build(
        SqlConnection connection, SqlTransaction transaction, SqlTableBinding binding,
        IReadOnlyList<(int Row, PlannedRecord Record)> records, List<TargetProblem> problems)
    {
        var table = new DataTable { Locale = CultureInfo.InvariantCulture };
        table.Columns.Add(RowColumn, typeof(int));
        foreach (var column in binding.WrittenColumns)
        {
            table.Columns.Add(column, typeof(object));
        }

        var lookups = binding.ForeignKeys.ToDictionary(
            pair => pair.Key, pair => Lookup(connection, transaction, pair.Value, records.Select(r => RawText(Value(binding, r.Record, pair.Key)))), StringComparer.Ordinal);
        foreach (var (row, record) in records)
        {
            if (Row(table, binding, row, record, lookups, problems) is { } staged)
            {
                table.Rows.Add(staged);
            }
        }

        return table;
    }

    /// <summary>The ids for the given keys in a foreign key's table: key text to id.</summary>
    public static Dictionary<string, object> Lookup(SqlConnection connection, SqlTransaction transaction, SqlForeignKey key, IEnumerable<string?> values)
    {
        var found = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var chunk in values.OfType<string>().Distinct(StringComparer.Ordinal).Chunk(LookupChunk))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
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

    private static DataRow? Row(
        DataTable table, SqlTableBinding binding, int row, PlannedRecord record,
        Dictionary<string, Dictionary<string, object>> lookups, List<TargetProblem> problems)
    {
        var staged = table.NewRow();
        staged[RowColumn] = row;
        foreach (var column in binding.WrittenColumns)
        {
            var value = Value(binding, record, column);
            if (lookups.TryGetValue(column, out var ids) && RawText(value) is { } text)
            {
                if (!ids.TryGetValue(text, out var id))
                {
                    var key = binding.ForeignKeys[column];
                    problems.Add(new TargetProblem(record.RecordSet, record.Key, record.SourceRow, "TARGET_FOREIGN_KEY_NOT_FOUND",
                        $"'{text}' in {column} matches no {key.MatchColumn} in {key.Table}."));
                    return null;
                }

                value = id;
            }

            staged[column] = ToDatabase(value);
        }

        return staged;
    }

    /// <summary>A database column's value for a record: a mapped value, or for a child its parent key or position.</summary>
    public static object? Value(SqlTableBinding binding, PlannedRecord record, string column)
    {
        if (binding.IsChild && (column == binding.ParentColumn || column == binding.SequenceColumn))
        {
            var slash = record.Key.LastIndexOf('/');
            return column == binding.ParentColumn
                ? record.Key[..slash]
                : int.Parse(record.Key[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
        }

        var columnKey = binding.Columns.First(pair => pair.Value == column).Key;
        return record.Values.GetValueOrDefault(columnKey);
    }

    private static string? RawText(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static object ToDatabase(object? value) => value switch
    {
        null => DBNull.Value,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        _ => value,
    };
}

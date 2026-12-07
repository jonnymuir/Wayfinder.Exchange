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
        var columns = Columns(binding);
        foreach (var column in columns)
        {
            table.Columns.Add(column.Database, typeof(object));
        }

        var lookups = binding.ForeignKeys.ToDictionary(
            pair => pair.Key, pair => Lookup(connection, transaction, pair.Value, records.Select(r => RawText(Value(binding, r.Record, columns.First(c => c.Database == pair.Key))))), StringComparer.Ordinal);
        foreach (var (row, record) in records)
        {
            if (Row(table, binding, (row, record), columns, lookups, problems) is { } staged)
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

    /// <summary>A database column a staged row carries, and the column key its value comes from, if it is a mapped value.</summary>
    internal readonly record struct StagedColumn(string Database, string? Key);

    /// <summary>Every column a staged row carries, worked out once for a record set rather than for each row.</summary>
    internal static IReadOnlyList<StagedColumn> Columns(SqlTableBinding binding)
    {
        var keys = binding.Columns.GroupBy(pair => pair.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
        return [.. binding.WrittenColumns.Select(column => new StagedColumn(column, keys.GetValueOrDefault(column)))];
    }

    private static DataRow? Row(
        DataTable table, SqlTableBinding binding, (int Row, PlannedRecord Record) planned, IReadOnlyList<StagedColumn> columns,
        Dictionary<string, Dictionary<string, object>> lookups, List<TargetProblem> problems)
    {
        var (row, record) = planned;
        var staged = table.NewRow();
        staged[RowColumn] = row;
        foreach (var stagedColumn in columns)
        {
            var column = stagedColumn.Database;
            var value = Value(binding, record, stagedColumn);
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

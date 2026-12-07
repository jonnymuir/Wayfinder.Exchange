using System.Data;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;
using static Wayfinder.Exchange.SqlServer.SqlNames;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>What writing one record set did: its diff, and each record inserted or updated (row index and I or U).</summary>
internal sealed record RecordSetOutcome(RecordSetDiff Diff, IReadOnlyList<(int Row, char Change)> Changes);

/// <summary>
/// Writes one record set inside the caller's transaction. Rows are bulk copied into a temporary staging
/// table with the target's own column types, each staged row is classified against the table (new,
/// changed, unchanged, or a refused backdated change), and then the table is changed with set-based
/// statements: children no longer in the file removed, changed rows updated or versioned, new rows inserted.
/// </summary>
internal sealed class StagedRecordSet(SqlConnection connection, SqlTransaction transaction, SqlTableBinding binding, int index)
{
    private const byte New = 0, Changed = 1, Unchanged = 2, Refused = 3;
    private readonly string _stage = $"[#stage{index}]";
    private readonly string _parents = $"[#parents{index}]";
    private readonly string _table = Table(binding.Table);

    public RecordSetOutcome Write(IReadOnlyList<(int Row, PlannedRecord Record)> records, IReadOnlyList<PlannedRecord> parents, List<TargetProblem> problems)
    {
        var rows = StagedRows.Build(connection, transaction, binding, records, problems);
        Execute($"SELECT TOP 0 CAST(0 AS int) AS [{StagedRows.RowColumn}], CAST(NULL AS tinyint) AS [__state], {Columns(binding.WrittenColumns, "t")} INTO {_stage} FROM {_table} t");
        Copy(rows, _stage);
        Execute(ClassifySql());
        var states = States();
        var refused = states.Where(pair => pair.Value == Refused).Select(pair => pair.Key).ToHashSet();
        foreach (var (_, record) in records.Where(r => refused.Contains(r.Row)))
        {
            problems.Add(new TargetProblem(record.RecordSet, record.Key, record.SourceRow, "TARGET_BACKDATED_CHANGE",
                $"The change applies from a date on or before the current version's {binding.EffectiveFromColumn}; versions are only added going forward."));
        }

        var deletes = binding.IsChild ? RemoveOldChildren(parents) : 0;
        Apply();
        Execute($"DROP TABLE {_stage}");
        var count = (byte state) => states.Count(pair => pair.Value == state);
        return new RecordSetOutcome(
            new RecordSetDiff(binding.RecordSet, count(New), count(Changed), count(Unchanged), deletes),
            [.. states.Where(pair => pair.Value is New or Changed).Select(pair => (pair.Key, pair.Value == New ? 'I' : 'U'))]);
    }

    private string ClassifySql()
    {
        var compared = binding.ComparedColumns;
        var changed = compared.Count == 0 ? "1 = 0" : $"EXISTS (SELECT {Columns(compared, "s")} EXCEPT SELECT {Columns(compared, "t")})";
        var backdated = binding.IsEffectiveDated ? $"s.{Column(binding.EffectiveFromColumn!)} <= t.{Column(binding.EffectiveFromColumn!)}" : "1 = 0";
        return $"UPDATE s SET s.[__state] = CASE WHEN t.{Column(binding.MatchColumns[0])} IS NULL THEN {New} " +
            $"WHEN {changed} THEN CASE WHEN {backdated} THEN {Refused} ELSE {Changed} END ELSE {Unchanged} END " +
            $"FROM {_stage} s LEFT JOIN {_table} t ON {Match(binding.MatchColumns, "s", "t")}{CurrentVersion("t")}";
    }

    private string CurrentVersion(string alias) => binding.IsEffectiveDated ? $" AND {alias}.{Column(binding.EffectiveToColumn!)} IS NULL" : "";

    private Dictionary<int, byte> States()
    {
        var states = new Dictionary<int, byte>();
        using var command = Command($"SELECT [{StagedRows.RowColumn}], [__state] FROM {_stage}");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            states[reader.GetInt32(0)] = reader.GetByte(1);
        }

        return states;
    }

    /// <summary>Removes the children of every parent in the commit that the file no longer has.</summary>
    private int RemoveOldChildren(IReadOnlyList<PlannedRecord> parents)
    {
        var parent = binding.ParentColumn!;
        var keys = parents.Select(record => (object)record.Key).ToList();
        if (binding.ForeignKeys.TryGetValue(parent, out var foreignKey))
        {
            var ids = StagedRows.Lookup(connection, transaction, foreignKey, parents.Select(record => record.Key));
            keys = [.. ids.Values];
        }

        var table = new DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
        table.Columns.Add(parent, typeof(object));
        keys.ForEach(key => table.Rows.Add(key));
        Execute($"SELECT TOP 0 t.{Column(parent)} INTO {_parents} FROM {_table} t");
        Copy(table, _parents);
        var removed = Execute(
            $"DELETE t FROM {_table} t WHERE t.{Column(parent)} IN (SELECT {Column(parent)} FROM {_parents}) " +
            $"AND NOT EXISTS (SELECT 1 FROM {_stage} s WHERE {Match(binding.MatchColumns, "s", "t")} AND s.[__state] <> {Refused})");
        Execute($"DROP TABLE {_parents}");
        return removed;
    }

    private void Apply()
    {
        var match = $"FROM {_table} t JOIN {_stage} s ON {Match(binding.MatchColumns, "s", "t")}{CurrentVersion("t")} WHERE s.[__state] = {Changed}";
        if (binding.IsEffectiveDated)
        {
            Execute($"UPDATE t SET t.{Column(binding.EffectiveToColumn!)} = s.{Column(binding.EffectiveFromColumn!)} {match}");
        }
        else if (binding.ComparedColumns.Count > 0)
        {
            Execute($"UPDATE t SET {string.Join(", ", binding.ComparedColumns.Select(c => $"t.{Column(c)} = s.{Column(c)}"))} {match}");
        }

        var inserted = binding.IsEffectiveDated ? $"({New}, {Changed})" : $"({New})";
        Execute($"INSERT INTO {_table} ({Columns(binding.WrittenColumns)}) SELECT {Columns(binding.WrittenColumns)} FROM {_stage} WHERE [__state] IN {inserted}");
    }

    private void Copy(DataTable rows, string destination)
    {
        using var copy = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepNulls, transaction) { DestinationTableName = destination, BulkCopyTimeout = 0 };
        foreach (DataColumn column in rows.Columns)
        {
            copy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }

        copy.WriteToServer(rows);
    }

    private int Execute(string sql)
    {
        using var command = Command(sql);
        return command.ExecuteNonQuery();
    }

    private SqlCommand Command(string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 0;
        return command;
    }
}

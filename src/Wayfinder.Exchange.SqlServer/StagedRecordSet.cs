using System.Data;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;
using static Wayfinder.Exchange.SqlServer.SqlNames;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>What writing one record set did: its diff, and the staging table that holds each row and what became of it, for the audit.</summary>
internal sealed record RecordSetOutcome(RecordSetDiff Diff, string Stage);

/// <summary>
/// Writes one record set inside the caller's transaction, set by set in the database rather than row by row
/// in memory. Rows are bulk copied, a batch at a time, into a temporary staging table with the target's own
/// column types. Foreign keys are looked up by joining their tables, and a row whose key matches nothing is
/// reported and left out, so nothing is ever written as a null instead. Each staged row is classified against
/// the table (new, changed, unchanged, or a refused backdated change), and then the table is changed:
/// children no longer in the file removed, changed rows updated or versioned, new rows inserted.
/// </summary>
internal sealed class StagedRecordSet(SqlConnection connection, SqlTransaction transaction, SqlTableBinding binding, int index)
{
    public const byte New = 0, Changed = 1, Unchanged = 2, Refused = 3;
    private readonly string _stage = $"[#stage{index}]";
    private readonly string _parents = $"[#parents{index}]";
    private readonly string _table = Table(binding.Table);
    private readonly IReadOnlyList<StagedRows.StagedColumn> _columns = StagedRows.Columns(binding);

    public RecordSetOutcome Write(IEnumerable<PlannedRecord> records, IReadOnlyList<PlannedRecord> parents, List<TargetProblem> problems)
    {
        Execute(CreateStageSql());
        StagedRows.Copy(connection, transaction, binding, records, _stage);
        ResolveForeignKeys(problems);
        Execute(ClassifySql());
        Refusals(problems);
        var deletes = binding.IsChild ? RemoveOldChildren(parents) : 0;
        var counts = Counts();
        Apply();
        var count = (byte state) => counts.GetValueOrDefault(state);
        return new RecordSetOutcome(new RecordSetDiff(binding.RecordSet, count(New), count(Changed), count(Unchanged), deletes), _stage);
    }

    /// <summary>
    /// The staging table: each row's position, state, key, source row and corrections, then the target's own
    /// columns. A foreign key column is staged empty, its value's text beside it, and taken from a second,
    /// never-matching copy of the table so that it may be empty until it is looked up.
    /// </summary>
    private string CreateStageSql()
    {
        var columns = _columns.Select(c => c.ForeignKeyText is { } text
            ? $"n.{Column(c.Database)}, CAST(NULL AS nvarchar(4000)) AS {Column(text)}"
            : $"t.{Column(c.Database)}");
        return $"SELECT TOP 0 CAST(0 AS int) AS [{StagedRows.RowColumn}], CAST(NULL AS tinyint) AS [__state], " +
            $"CAST(NULL AS nvarchar(450)) AS [{StagedRows.KeyColumn}], CAST(NULL AS nvarchar(50)) AS [{StagedRows.SourceColumn}], " +
            $"CAST(NULL AS nvarchar(max)) AS [{StagedRows.CorrectionsColumn}], {string.Join(", ", columns)} " +
            $"INTO {_stage} FROM {_table} t LEFT JOIN {_table} n ON 1 = 0";
    }

    /// <summary>Looks up every foreign key by exact text in its table; a row whose key matches nothing is reported and left out.</summary>
    private void ResolveForeignKeys(List<TargetProblem> problems)
    {
        var foreignKeys = _columns.Where(c => c.ForeignKeyText is not null).ToList();
        if (foreignKeys.Count == 0)
        {
            return;
        }

        foreach (var column in foreignKeys)
        {
            var key = binding.ForeignKeys[column.Database];
            var match = $"CONVERT(nvarchar(4000), f.{Column(key.MatchColumn)})";
            var text = $"s.{Column(column.ForeignKeyText!)}";
            Execute($"UPDATE s SET s.{Column(column.Database)} = f.{Column(key.IdColumn)} FROM {_stage} s JOIN {Table(key.Table)} f " +
                $"ON {match} COLLATE Latin1_General_BIN2 = {text} COLLATE Latin1_General_BIN2 AND DATALENGTH({match}) = DATALENGTH({text})");
        }

        var unmatched = foreignKeys.Select(c => $"({Column(c.ForeignKeyText!)} IS NOT NULL AND {Column(c.Database)} IS NULL)").ToList();
        using (var command = Command(
            $"SELECT [{StagedRows.KeyColumn}], [{StagedRows.SourceColumn}], {string.Join(", ", foreignKeys.Select((c, i) => $"CASE WHEN {unmatched[i]} THEN {Column(c.ForeignKeyText!)} END"))} " +
            $"FROM {_stage} WHERE {string.Join(" OR ", unmatched)} ORDER BY [{StagedRows.RowColumn}]"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var first = Enumerable.Range(0, foreignKeys.Count).First(i => !reader.IsDBNull(i + 2));
                var key = binding.ForeignKeys[foreignKeys[first].Database];
                problems.Add(new TargetProblem(binding.RecordSet, reader.GetString(0), reader.GetString(1), "TARGET_FOREIGN_KEY_NOT_FOUND",
                    $"'{reader.GetString(first + 2)}' in {foreignKeys[first].Database} matches no {key.MatchColumn} in {key.Table}."));
            }
        }

        Execute($"DELETE FROM {_stage} WHERE {string.Join(" OR ", unmatched)}");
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

    /// <summary>A problem for each staged row whose change is dated on or before the current version's.</summary>
    private void Refusals(List<TargetProblem> problems)
    {
        using var command = Command($"SELECT [{StagedRows.KeyColumn}], [{StagedRows.SourceColumn}] FROM {_stage} WHERE [__state] = {Refused} ORDER BY [{StagedRows.RowColumn}]");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            problems.Add(new TargetProblem(binding.RecordSet, reader.GetString(0), reader.GetString(1), "TARGET_BACKDATED_CHANGE",
                $"The change applies from a date on or before the current version's {binding.EffectiveFromColumn}; versions are only added going forward."));
        }
    }

    private Dictionary<byte, int> Counts()
    {
        var counts = new Dictionary<byte, int>();
        using var command = Command($"SELECT [__state], COUNT(*) FROM {_stage} GROUP BY [__state]");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            counts[reader.GetByte(0)] = reader.GetInt32(1);
        }

        return counts;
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

        using var table = new DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
        table.Columns.Add(parent, typeof(object));
        keys.ForEach(key => table.Rows.Add(key));
        Execute($"SELECT TOP 0 t.{Column(parent)} INTO {_parents} FROM {_table} t");
        StagedRows.Write(connection, transaction, table, _parents);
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

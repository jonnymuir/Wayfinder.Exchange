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
/// the table by its key (new, changed or unchanged), and then the table is changed: changed rows updated and
/// new rows inserted.
/// </summary>
internal sealed class StagedRecordSet(SqlConnection connection, SqlTransaction transaction, SqlTableBinding binding, int index)
{
    public const byte New = 0, Changed = 1, Unchanged = 2;
    private readonly string _stage = $"[#stage{index}]";
    private readonly string _table = Table(binding.Table);
    private readonly IReadOnlyList<StagedRows.StagedColumn> _columns = StagedRows.Columns(binding);

    public RecordSetOutcome Write(IEnumerable<PlannedRecord> records, List<TargetProblem> problems)
    {
        Execute(CreateStageSql());
        StagedRows.Copy(connection, transaction, binding, records, _stage);
        ResolveForeignKeys(problems);
        Execute(ClassifySql());
        var counts = Counts();
        Apply();
        var count = (byte state) => counts.GetValueOrDefault(state);
        return new RecordSetOutcome(new RecordSetDiff(binding.RecordSet, count(New), count(Changed), count(Unchanged)), _stage);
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
        var key = Column(binding.KeyColumn);
        return $"UPDATE s SET s.[__state] = CASE WHEN t.{key} IS NULL THEN {New} WHEN {changed} THEN {Changed} ELSE {Unchanged} END " +
            $"FROM {_stage} s LEFT JOIN {_table} t ON s.{key} = t.{key}";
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

    private void Apply()
    {
        var key = Column(binding.KeyColumn);
        if (binding.ComparedColumns.Count > 0)
        {
            Execute($"UPDATE t SET {string.Join(", ", binding.ComparedColumns.Select(c => $"t.{Column(c)} = s.{Column(c)}"))} " +
                $"FROM {_table} t JOIN {_stage} s ON s.{key} = t.{key} WHERE s.[__state] = {Changed}");
        }

        Execute($"INSERT INTO {_table} ({Columns(binding.WrittenColumns)}) SELECT {Columns(binding.WrittenColumns)} FROM {_stage} WHERE [__state] = {New}");
    }

    private void Execute(string sql)
    {
        using var command = Command(sql);
        command.ExecuteNonQuery();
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

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;
using static Wayfinder.Exchange.SqlServer.SqlNames;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// The audit tables: <c>batch</c>, one row per committed batch with its lineage, a hash of what it
/// wrote, its receipt and the run record of the run that loaded it; and <c>row_lineage</c>, one row per record it inserted or updated, with the
/// source row and the overrides applied to it. A batch id is committed once: committing it again returns
/// the first receipt and writes nothing, and committing different records under it is refused.
/// </summary>
internal sealed class AuditLog(string schema)
{
    private string Batches => $"{Column(schema)}.[batch]";
    private string Lineage => $"{Column(schema)}.[row_lineage]";

    public void Ensure(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"IF SCHEMA_ID(@schema) IS NULL EXEC('CREATE SCHEMA {Column(schema)}');" +
            $"IF OBJECT_ID(@batches) IS NULL CREATE TABLE {Batches} (batch_id nvarchar(200) NOT NULL PRIMARY KEY, blueprint_key nvarchar(200) NOT NULL, " +
            "blueprint_version int NOT NULL, blueprint_hash nvarchar(100) NOT NULL, source_file_hash nvarchar(100) NOT NULL, plan_hash char(64) NOT NULL, " +
            "committed_at datetimeoffset NOT NULL, receipt nvarchar(max) NOT NULL, run_record nvarchar(max) NULL);" +
            $"IF OBJECT_ID(@lineage) IS NULL CREATE TABLE {Lineage} (batch_id nvarchar(200) NOT NULL, record_set nvarchar(200) NOT NULL, " +
            "row_key nvarchar(450) NOT NULL, change char(1) NOT NULL, source_row nvarchar(50) NOT NULL, corrections nvarchar(max) NOT NULL, " +
            "PRIMARY KEY (batch_id, record_set, row_key));";
        command.Parameters.AddWithValue("@schema", schema);
        command.Parameters.AddWithValue("@batches", Batches);
        command.Parameters.AddWithValue("@lineage", Lineage);
        command.ExecuteNonQuery();
    }

    /// <summary>The receipt of a batch already committed with the same records, or null if it was never committed.</summary>
    public CommitReceipt? Replayed(SqlConnection connection, SqlTransaction transaction, string batchId, string planHash)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT plan_hash, receipt FROM {Batches} WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = @id";
        command.Parameters.AddWithValue("@id", batchId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return reader.GetString(0) == planHash
            ? JsonSerializer.Deserialize<CommitReceipt>(reader.GetString(1))
            : throw new TargetRejectedException([new TargetProblem("", "", "", "TARGET_BATCH_ALREADY_COMMITTED",
                $"Batch {batchId} was already committed with different records; a batch id is committed once.")]);
    }

    /// <summary>
    /// Records a committed batch: its lineage and receipt, and from each record set's staging table a lineage row
    /// for every record it inserted or updated.
    /// </summary>
    public void Write(
        SqlConnection connection, SqlTransaction transaction, BatchLineage lineage, string planHash, CommitReceipt receipt,
        IEnumerable<(string RecordSet, string Stage)> stages)
    {
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"INSERT INTO {Batches} VALUES (@id, @key, @version, @blueprintHash, @sourceHash, @planHash, @at, @receipt, @runRecord)";
            command.Parameters.AddWithValue("@id", lineage.BatchId);
            command.Parameters.AddWithValue("@key", lineage.Mapping.Key);
            command.Parameters.AddWithValue("@version", lineage.Mapping.Version);
            command.Parameters.AddWithValue("@blueprintHash", lineage.Mapping.Hash);
            command.Parameters.AddWithValue("@sourceHash", lineage.SourceFileHash);
            command.Parameters.AddWithValue("@planHash", planHash);
            command.Parameters.AddWithValue("@at", lineage.CommittedAt);
            command.Parameters.AddWithValue("@receipt", JsonSerializer.Serialize(receipt));
            command.Parameters.AddWithValue("@runRecord", (object?)lineage.RunRecord ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        foreach (var (recordSet, stage) in stages)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 0;
            command.CommandText =
                $"INSERT INTO {Lineage} (batch_id, record_set, row_key, change, source_row, corrections) " +
                $"SELECT @id, @set, [{StagedRows.KeyColumn}], CASE [__state] WHEN {StagedRecordSet.New} THEN 'I' ELSE 'U' END, " +
                $"[{StagedRows.SourceColumn}], [{StagedRows.CorrectionsColumn}] FROM {stage} WHERE [__state] IN ({StagedRecordSet.New}, {StagedRecordSet.Changed})";
            command.Parameters.AddWithValue("@id", lineage.BatchId);
            command.Parameters.AddWithValue("@set", recordSet);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// A hash of exactly what a plan writes, so a replayed batch id can be told apart from a reused one. It is
    /// taken a record at a time, over the same JSON as the whole list of records serialized at once.
    /// </summary>
    public static string PlanHash(IEnumerable<PlannedRecord> records)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("["u8);
        var first = true;
        foreach (var record in records)
        {
            if (!first)
            {
                hash.AppendData(","u8);
            }

            first = false;
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                record.RecordSet,
                record.Key,
                Values = new SortedDictionary<string, object?>(record.Values.ToDictionary(), StringComparer.Ordinal),
                record.SourceRow,
                record.Corrections,
            }));
        }

        hash.AppendData("]"u8);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

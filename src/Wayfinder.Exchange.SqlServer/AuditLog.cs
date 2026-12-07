using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;
using static Wayfinder.Exchange.SqlServer.SqlNames;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// The audit tables: <c>batch</c>, one row per committed batch with its lineage, a hash of what it
/// wrote and its receipt; and <c>row_lineage</c>, one row per record it inserted or updated, with the
/// source row and any people's corrections. A batch id is committed once: committing it again returns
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
            "committed_at datetimeoffset NOT NULL, receipt nvarchar(max) NOT NULL);" +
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

    public void Write(
        SqlConnection connection, SqlTransaction transaction, BatchLineage lineage, string planHash, CommitReceipt receipt,
        IEnumerable<(PlannedRecord Record, char Change)> changes)
    {
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"INSERT INTO {Batches} VALUES (@id, @key, @version, @blueprintHash, @sourceHash, @planHash, @at, @receipt)";
            command.Parameters.AddWithValue("@id", lineage.BatchId);
            command.Parameters.AddWithValue("@key", lineage.BlueprintKey);
            command.Parameters.AddWithValue("@version", lineage.BlueprintVersion);
            command.Parameters.AddWithValue("@blueprintHash", lineage.BlueprintHash);
            command.Parameters.AddWithValue("@sourceHash", lineage.SourceFileHash);
            command.Parameters.AddWithValue("@planHash", planHash);
            command.Parameters.AddWithValue("@at", lineage.CommittedAt);
            command.Parameters.AddWithValue("@receipt", JsonSerializer.Serialize(receipt));
            command.ExecuteNonQuery();
        }

        var rows = new DataTable { Locale = CultureInfo.InvariantCulture };
        foreach (var name in new[] { "batch_id", "record_set", "row_key", "change", "source_row", "corrections" })
        {
            rows.Columns.Add(name, typeof(string));
        }

        foreach (var (record, change) in changes)
        {
            rows.Rows.Add(lineage.BatchId, record.RecordSet, record.Key, change.ToString(), record.SourceRow, JsonSerializer.Serialize(record.Corrections));
        }

        using var copy = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction) { DestinationTableName = Lineage, BulkCopyTimeout = 0 };
        copy.WriteToServer(rows);
    }

    /// <summary>A hash of exactly what a plan writes, so a replayed batch id can be told apart from a reused one.</summary>
    public static string PlanHash(CommitPlan plan)
    {
        var records = plan.Records.Select(record => new
        {
            record.RecordSet,
            record.Key,
            Values = new SortedDictionary<string, object?>(record.Values.ToDictionary(), StringComparer.Ordinal),
            record.SourceRow,
            record.Corrections,
        });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(records))));
    }
}

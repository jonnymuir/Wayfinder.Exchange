using System.Text.Json;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.SupportSystem;

/// <summary>
/// Reads people's corrections from each record set's latest review dataset: the corrections earlier
/// rounds applied (the dataset's hidden column) overridden by any edit made since (a cell whose value
/// now differs from what was ingested), each attributed to who made it and when. Wayfinder keeps the
/// corrections as an audit trail; Exchange only reads them.
/// </summary>
internal static class DatasetCorrections
{
    private const int PageSize = 500;

    /// <summary>Where a request's review datasets live: the store, and the request that owns them.</summary>
    public sealed record Source(IBulkDatasetStore? Datasets, string InstanceId);

    public static async Task<IReadOnlyList<SourceCorrection>> ReadAsync(
        Source source,
        MappingBlueprint blueprint,
        IReadOnlyDictionary<string, SupportSystemInputValue> inputs,
        CancellationToken ct)
    {
        var (datasets, instanceId) = source;
        var corrections = new List<SourceCorrection>();
        foreach (var recordSet in blueprint.RecordSets)
        {
            var datasetId = inputs.GetValueOrDefault(ExchangeSupportSystem.DatasetInput(recordSet.Key))?.RawValue as string;
            if (datasets is null || string.IsNullOrWhiteSpace(datasetId))
            {
                continue;
            }

            await foreach (var row in RowsAsync(datasets, instanceId, datasetId, ct))
            {
                corrections.AddRange(Merge(recordSet, row));
            }
        }

        return corrections;
    }

    private static async IAsyncEnumerable<BulkDatasetRow> RowsAsync(
        IBulkDatasetStore datasets, string instanceId, string datasetId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        for (var page = 0; ; page++)
        {
            var rows = await datasets.GetRowsAsync(instanceId, datasetId, BulkDatasetRowFilter.All, page, PageSize, ct);
            foreach (var row in rows?.Rows ?? [])
            {
                yield return row;
            }

            if (rows is null || (page + 1) * PageSize >= rows.TotalMatchingRowCount)
            {
                yield break;
            }
        }
    }

    /// <summary>One row's corrections: what earlier rounds applied, overridden column by column by edits made in this round.</summary>
    private static List<SourceCorrection> Merge(RecordSetDefinition recordSet, BulkDatasetRow row)
    {
        var merged = Applied(row).ToDictionary(correction => correction.Column, StringComparer.Ordinal);
        foreach (var column in recordSet.Columns.Select(column => column.Key).Where(key => Edited(row, key)))
        {
            var latest = row.Corrections.LastOrDefault(correction => correction.ColumnKey == column);
            merged[column] = new SourceCorrection(
                row.RowKey,
                column,
                Blank(row.CurrentValues.GetValueOrDefault(column)),
                latest?.CorrectedBy ?? "unknown",
                latest?.CorrectedAt ?? DateTimeOffset.UnixEpoch);
        }

        return [.. merged.Values];
    }

    private static IEnumerable<SourceCorrection> Applied(BulkDatasetRow row)
    {
        var stored = row.OriginalValues.GetValueOrDefault(ReviewFile.CorrectionsColumn);
        return string.IsNullOrWhiteSpace(stored)
            ? []
            : (JsonSerializer.Deserialize<List<AppliedCorrection>>(stored) ?? [])
                .Select(correction => new SourceCorrection(row.RowKey, correction.Column, correction.Value, correction.By, correction.At));
    }

    private static bool Edited(BulkDatasetRow row, string column) =>
        !string.Equals(row.CurrentValues.GetValueOrDefault(column) ?? "", row.OriginalValues.GetValueOrDefault(column) ?? "", StringComparison.Ordinal);

    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

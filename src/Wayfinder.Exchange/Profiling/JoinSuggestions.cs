using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Profiling;

/// <summary>A column whose values are found in another file's key column: very likely a reference to that file's rows.</summary>
public sealed record JoinSuggestion(string File, string Column, string KeyFile, string KeyColumn, int Matched, int Filled);

/// <summary>
/// Suggests how an extract's files join. A column is a candidate key when every row has a value and no value
/// repeats. Another file's column is suggested as referring to it when at least nine in ten of its values
/// are found among the key's values. Columns are named by their header, read from each file's suggested
/// header row. Suggestions are evidence for an author, never applied on their own.
/// </summary>
public static class JoinSuggestions
{
    private const decimal Threshold = 0.9m;

    /// <summary>A column's non-blank values, and how many rows the file has.</summary>
    private sealed record ProfiledColumn(string File, string Header, IReadOnlyList<string> Values, int Rows)
    {
        public bool IsKey => Values.Count == Rows && Rows > 0 && Values.Distinct(StringComparer.Ordinal).Count() == Rows;
    }

    public static IReadOnlyList<JoinSuggestion> Find(IReadOnlyList<ExtractFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var columns = files.SelectMany(file => Columns(file.Name, file.Snapshot.Sheets[0])).ToList();
        var keys = columns.Where(c => c.IsKey).ToList();
        return [.. from column in columns
                   from key in keys
                   where key.File != column.File && column.Values.Count > 0
                   let set = key.Values.ToHashSet(StringComparer.Ordinal)
                   let matched = column.Values.Count(set.Contains)
                   where matched >= Threshold * column.Values.Count
                   orderby column.File, column.Header, key.File, key.Header
                   select new JoinSuggestion(column.File, column.Header, key.File, key.Header, matched, column.Values.Count)];
    }

    private static IEnumerable<ProfiledColumn> Columns(string file, RawSheet sheet)
    {
        var profile = SourceProfiler.Profile(new RawBatchSnapshot("", [sheet]), maskValues: false).Sheets[0];
        var header = sheet.Rows.FirstOrDefault(r => r.RowNumber == profile.SuggestedHeaderRow);
        var rows = sheet.Rows.Where(r => r.RowNumber > profile.SuggestedHeaderRow).ToList();
        foreach (var cell in header?.Cells ?? [])
        {
            var values = rows.Select(r => r.Cells.FirstOrDefault(c => c.Column == cell.Column)?.Value.Trim()).OfType<string>().Where(v => v.Length > 0);
            yield return new ProfiledColumn(file, cell.Value.Trim(), [.. values], rows.Count);
        }
    }
}

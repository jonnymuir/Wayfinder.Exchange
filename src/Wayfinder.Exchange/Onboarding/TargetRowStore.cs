using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A target row as a run made it.</summary>
internal sealed class TargetRowCodec : IRowCodec<TargetRow>
{
    public static readonly TargetRowCodec Instance = new();

    public void Write(BinaryWriter writer, TargetRow row)
    {
        writer.Write(row.Table);
        writer.Write(row.Key);
        ValueCodec.WriteText(writer, row.Id);
        ValueCodec.WriteGroup(writer, row.Values);
        writer.Write(row.SourceRow);
        ValueCodec.WriteText(writer, row.AggregateKey);
        writer.Write((byte)row.Status);
        ValueCodec.WriteIssues(writer, row.Issues);
        ValueCodec.WriteCorrections(writer, row.Corrections);
    }

    public TargetRow Read(BinaryReader reader) => new(
        reader.ReadString(), reader.ReadString(), ValueCodec.ReadText(reader), ValueCodec.ReadGroup(reader), reader.ReadString(),
        ValueCodec.ReadText(reader), (RowStatus)reader.ReadByte(), ValueCodec.ReadIssues(reader), ValueCodec.ReadCorrections(reader) ?? []);
}

/// <summary>What one target table's rows came to: how many, how many would load, and their issues by code.</summary>
internal sealed record TargetTally(string Table, int Rows, int WouldLoad, IReadOnlyDictionary<string, int> IssueCounts);

/// <summary>
/// Every target row a run made, table by table in the order they were filled. An aggregate with an error in
/// any source or target row is only known once every table is filled, so it is applied as rows are read back:
/// each row of it that has no error of its own is held. Rows of one table that share a key are each an error,
/// since a load merges by key and could not tell them apart; a table's keys are kept only while it is filled, as
/// hashes, and its rows are read again only when two share one.
/// </summary>
internal sealed class TargetRows(IReadOnlySet<string> sourceHeld) : IDisposable
{
    private readonly List<(string Table, RowSpill<TargetRow> Rows)> _tables = [];
    private readonly HashSet<string> _held = new(sourceHeld, StringComparer.Ordinal);
    private readonly TargetKeys _keys = new();

    /// <summary>The tables, in the order they were filled.</summary>
    public IEnumerable<string> Tables => _tables.Select(t => t.Table);

    public RowSpill<TargetRow> Add(string table, SpillFolder? folder)
    {
        var rows = new RowSpill<TargetRow>(TargetRowCodec.Instance, folder);
        _tables.Add((table, rows));
        _keys.Start();
        return rows;
    }

    /// <summary>Notes the key of a row just made for the table being filled.</summary>
    public void Keyed(TargetRow row) => _keys.Note(row);

    /// <summary>The table being filled is done: when rows of it share a key, each of them holds its aggregate.</summary>
    public void Filled(string table)
    {
        if (_keys.Finish(table))
        {
            foreach (var row in _tables.Single(t => t.Table == table).Rows.Read().Where(_keys.IsShared))
            {
                Failed(row.AggregateKey);
            }
        }
    }

    /// <summary>A target row with an error holds its aggregate.</summary>
    public void Failed(string? aggregateKey)
    {
        if (aggregateKey is not null)
        {
            _held.Add(aggregateKey);
        }
    }

    /// <summary>A table's rows as finally decided, in the order they were made.</summary>
    public IEnumerable<TargetRow> Rows(string table) => _tables.Single(t => t.Table == table).Rows.Read().Select(row =>
        _keys.IsShared(row) ? TargetKeys.Duplicate(row)
        : row.Status != RowStatus.Error && row.AggregateKey is not null && _held.Contains(row.AggregateKey) ? row with { Status = RowStatus.Held }
        : row);

    public IReadOnlyList<TargetTableResult> Materialise() => [.. Tables.Select(table => new TargetTableResult(table, [.. Rows(table)]))];

    /// <summary>One pass over every table: its counts and issues.</summary>
    public IReadOnlyList<TargetTally> Tally() => [.. Tables.Select(table =>
    {
        var (rows, wouldLoad) = (0, 0);
        var issues = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in Rows(table))
        {
            rows++;
            wouldLoad += row.WouldLoad ? 1 : 0;
            foreach (var issue in row.Issues)
            {
                issues[issue.Code] = issues.GetValueOrDefault(issue.Code) + 1;
            }
        }

        return new TargetTally(table, rows, wouldLoad, issues);
    })];

    /// <summary>The rows a load would write, table by table in write order, and how many aggregates are held.</summary>
    public Targets.CommitPlan Plan()
    {
        var planned = Planned();
        return new([.. planned.All()], planned.HeldAggregates);
    }

    /// <summary>The same rows as <see cref="Plan"/>, read table by table as a load writes them.</summary>
    public Targets.PlanRecords Planned()
    {
        var (count, held) = (0, new HashSet<string>(StringComparer.Ordinal));
        foreach (var row in Tables.SelectMany(Rows))
        {
            count += row.WouldLoad ? 1 : 0;
            if (row.Status == RowStatus.Held)
            {
                held.Add(row.AggregateKey!);
            }
        }

        return new Targets.PlanRecords([.. Tables], table => Rows(table).Where(row => row.WouldLoad)
            .Select(row => new Targets.PlannedRecord(table, row.Key, row.Values, row.SourceRow, row.Corrections)), count, held.Count);
    }

    public void Dispose() => _tables.ForEach(t => t.Rows.Dispose());
}

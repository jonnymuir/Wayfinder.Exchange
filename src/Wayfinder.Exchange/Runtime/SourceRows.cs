using System.Globalization;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Every source row a run decided, kept as each record set was read and finished once all were. What is only
/// known at the end is applied as rows are read back: a key another row shares, and an aggregate held because
/// a row in it has an error, with the reason on its root. The rows read back are exactly those a simulation
/// holding everything in memory would give, in the same order.
/// </summary>
internal sealed class SourceRows : IDisposable
{
    private readonly SpillFolder? _folder;
    private readonly List<(string Key, RowSpill<SimulatedRow> Rows, Dictionary<string, SimulationIssue> Duplicates)> _sets = [];
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SimulationIssue> _heldRoots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _issueCounts = new(StringComparer.Ordinal);

    public SourceRows(MappingBlueprint blueprint, string blueprintHash, string sourceFileHash, SpillFolder? folder)
    {
        (BlueprintKey, BlueprintVersion, BlueprintHash, SourceFileHash, _folder) = (blueprint.Key, blueprint.Version, blueprintHash, sourceFileHash, folder);
    }

    public string BlueprintKey { get; }

    public int BlueprintVersion { get; }

    public string BlueprintHash { get; }

    public string SourceFileHash { get; }

    public IReadOnlyList<SimulationIssue> BatchIssues { get; private set; } = [];

    public BatchStatus Status => BatchIssues.Any(i => i.Severity == IssueSeverity.Error) ? BatchStatus.Rejected : BatchStatus.Completed;

    public SimulationSummary Summary { get; private set; } = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>The aggregates held because a row in them has an error.</summary>
    public IReadOnlySet<string> HeldAggregates => _held;

    /// <summary>How many times each issue code is on a row, batch issues aside.</summary>
    public IReadOnlyDictionary<string, int> RowIssueCounts => _issueCounts;

    /// <summary>The record sets, in source profile order; none when the batch was rejected before any row was read.</summary>
    public IEnumerable<string> RecordSets => _sets.Select(set => set.Key);

    /// <summary>Starts keeping a record set's rows, in the order they are read.</summary>
    public RowSpill<SimulatedRow> Add(string recordSet)
    {
        var rows = new RowSpill<SimulatedRow>(SimulatedRowCodec.Instance, _folder);
        _sets.Add((recordSet, rows, []));
        return rows;
    }

    /// <summary>Once a record set is read: the issues on its rows whose key another row shares.</summary>
    public void Duplicates(Dictionary<string, SimulationIssue> duplicates)
    {
        var (key, rows, _) = _sets[^1];
        _sets[^1] = (key, rows, duplicates);
    }

    /// <summary>A record set's rows as finally decided, in source order; none when the batch was rejected before it was read.</summary>
    public IEnumerable<SimulatedRow> Rows(string recordSet)
    {
        var index = _sets.FindIndex(s => s.Key == recordSet);
        if (index < 0)
        {
            return [];
        }

        var (_, rows, duplicates) = _sets[index];
        return rows.Read().Select(row => Decided(WithDuplicate(row, duplicates)));
    }

    public SimulationResult Materialise() => new()
    {
        BlueprintKey = BlueprintKey,
        BlueprintVersion = BlueprintVersion,
        BlueprintHash = BlueprintHash,
        SourceFileHash = SourceFileHash,
        Status = Status,
        BatchIssues = BatchIssues,
        Summary = Summary,
        RecordSets = [.. _sets.Select(set => new RecordSetResult(set.Key, [.. Rows(set.Key)]))],
    };

    /// <summary>
    /// Once every record set is read: the batch's issues, and one pass over every row to find the held
    /// aggregates, what holds each, and the counts.
    /// </summary>
    public SourceRows Finish(IReadOnlyList<SimulationIssue> batchIssues)
    {
        BatchIssues = batchIssues;
        var tally = new Tally();
        for (var i = 0; i < _sets.Count; i++)
        {
            foreach (var row in _sets[i].Rows.Read().Select(row => WithDuplicate(row, _sets[i].Duplicates)))
            {
                tally.Count(i, row);
                row.Issues.ToList().ForEach(issue => Increment(issue.Code));
            }
        }

        _held.UnionWith(tally.Held);
        foreach (var (root, failing) in tally.Failing)
        {
            var reasons = failing.OrderBy(f => f.Key).Select(f => $"{f.Value.ToString(CultureInfo.InvariantCulture)} {_sets[f.Key].Key}");
            _heldRoots[root] = new SimulationIssue("AGGREGATE_HELD", IssueSeverity.Warning, $"Held until these rows are fixed: {string.Join(", ", reasons)}.");
            Increment("AGGREGATE_HELD");
        }

        Summary = tally.Summary();
        return this;
    }

    private void Increment(string code) => _issueCounts[code] = _issueCounts.GetValueOrDefault(code) + 1;

    private static SimulatedRow WithDuplicate(SimulatedRow row, Dictionary<string, SimulationIssue> duplicates) =>
        duplicates.TryGetValue(row.RowKey, out var issue) ? row with { Issues = [.. row.Issues, issue] } : row;

    /// <summary>A row with its final status, and on the root of a held aggregate, what is holding it.</summary>
    private SimulatedRow Decided(SimulatedRow row)
    {
        if (row.RowKey == row.AggregateKey && _heldRoots.TryGetValue(row.RowKey, out var held))
        {
            row = row with { Issues = [.. row.Issues, held] };
        }

        var status = HasError(row) ? RowStatus.Error
            : row.AggregateKey is not null && _held.Contains(row.AggregateKey) ? RowStatus.Held
            : row.Issues.Count > 0 ? RowStatus.Warning
            : RowStatus.Clean;
        return row with { Status = status };
    }

    private static bool HasError(SimulatedRow row) => row.Issues.Any(issue => issue.Severity == IssueSeverity.Error);

    public void Dispose() => _sets.ForEach(set => set.Rows.Dispose());

    /// <summary>The counts kept over one pass of every row: which aggregates are held and why, and how many rows pass.</summary>
    private sealed class Tally
    {
        private readonly HashSet<string> _aggregates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (int Clean, int Warning)> _passing = new(StringComparer.Ordinal);
        private (int Total, int Clean, int Warning, int Error) _rows;

        public HashSet<string> Held { get; } = new(StringComparer.Ordinal);

        /// <summary>For each held aggregate, how many rows in each record set other than its root have errors.</summary>
        public Dictionary<string, Dictionary<int, int>> Failing { get; } = new(StringComparer.Ordinal);

        public void Count(int recordSet, SimulatedRow row)
        {
            _rows.Total++;
            var aggregate = row.AggregateKey;
            if (aggregate is not null)
            {
                _aggregates.Add(aggregate);
            }

            if (HasError(row))
            {
                _rows.Error++;
                Fail(recordSet, row, aggregate);
                return;
            }

            var warning = row.Issues.Count > 0;
            _rows = warning ? _rows with { Warning = _rows.Warning + 1 } : _rows with { Clean = _rows.Clean + 1 };
            if (aggregate is not null)
            {
                var (clean, warnings) = _passing.GetValueOrDefault(aggregate);
                _passing[aggregate] = warning ? (clean, warnings + 1) : (clean + 1, warnings);
            }
        }

        private void Fail(int recordSet, SimulatedRow row, string? aggregate)
        {
            if (aggregate is null)
            {
                return;
            }

            Held.Add(aggregate);
            if (row.RowKey != aggregate)
            {
                var failing = Failing.TryGetValue(aggregate, out var found) ? found : Failing[aggregate] = [];
                failing[recordSet] = failing.GetValueOrDefault(recordSet) + 1;
            }
        }

        /// <summary>The counts once every row is seen: a passing row in a held aggregate is held.</summary>
        public SimulationSummary Summary()
        {
            var heldPassing = Held.Select(aggregate => _passing.GetValueOrDefault(aggregate)).ToList();
            var (heldClean, heldWarning) = (heldPassing.Sum(p => p.Clean), heldPassing.Sum(p => p.Warning));
            return new SimulationSummary(
                TotalRows: _rows.Total,
                CleanRows: _rows.Clean - heldClean,
                WarningRows: _rows.Warning - heldWarning,
                ErrorRows: _rows.Error,
                HeldRows: heldClean + heldWarning,
                CommittableAggregates: _aggregates.Count - Held.Count,
                HeldAggregates: Held.Count);
        }
    }
}

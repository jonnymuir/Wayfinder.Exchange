using System.Data;
using Microsoft.Data.SqlClient;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Writes committed records to SQL Server. Each record set is staged, its foreign keys looked up, and
/// merged into its bound table, all in one serializable transaction with the audit rows, so a commit is
/// all or nothing. <see cref="Diff"/> does the same work and rolls it back, so what a person is shown
/// before committing is exactly what the commit would do, including any problem that would stop it.
/// </summary>
public sealed class SqlServerExchangeTarget : IExchangeTarget
{
    private readonly SqlServerTargetOptions _options;
    private readonly Dictionary<string, SqlTableBinding> _bindings;
    private readonly AuditLog _audit;
    private volatile bool _auditReady;

    public SqlServerExchangeTarget(SqlServerTargetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var problems = options.Bindings.Select(b => b.Problem() is { } problem ? $"The binding for '{b.RecordSet}' {problem}." : null).OfType<string>().ToList();
        if (problems.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(options));
        }

        _options = options;
        _bindings = options.Bindings.ToDictionary(b => b.RecordSet, StringComparer.Ordinal);
        _audit = new AuditLog(options.AuditSchema);
    }

    public TargetDiff Diff(CommitPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Apply(new PlanToWrite(plan.Stream(), () => AuditLog.PlanHash(plan.Records)), null, Nothing, (_, _) => false).Diff;
    }

    public CommitReceipt Commit(CommitPlan plan, BatchLineage lineage)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(lineage);
        var (diff, receipt, _) = Apply(new PlanToWrite(plan.Stream(), () => AuditLog.PlanHash(plan.Records)), lineage, Nothing, (written, _) => written.Problems.Count == 0);
        return receipt ?? throw new TargetRejectedException(diff.Problems);
    }

    private static int Nothing(SqlConnection connection, SqlTransaction transaction) => 0;

    /// <summary>
    /// Writes the plan inside one serializable transaction, then lets <paramref name="inspect"/> look at the
    /// written tables before anything is decided. It commits, with the audit, only when there is a
    /// <paramref name="lineage"/> and <paramref name="commitIf"/> agrees; otherwise it rolls back, so the
    /// diff and the inspection describe exactly what a commit would leave. A batch already committed with
    /// the same records is written and inspected again, rolled back, and its first receipt returned.
    /// </summary>
    internal (TargetDiff Diff, CommitReceipt? Receipt, T Inspected) Apply<T>(
        PlanToWrite toWrite, BatchLineage? lineage, Func<SqlConnection, SqlTransaction, T> inspect, Func<TargetDiff, T, bool> commitIf)
    {
        ArgumentNullException.ThrowIfNull(toWrite);
        var plan = toWrite.Records;
        using var connection = Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        var hash = lineage is null ? "" : toWrite.Hash();
        var replayed = lineage is null ? null : _audit.Replayed(connection, transaction, lineage.BatchId, hash);
        var (diff, stages) = Write(connection, transaction, plan);
        var inspected = inspect(connection, transaction);
        var commit = lineage is not null && replayed is null && commitIf(diff, inspected);
        if (!commit)
        {
            transaction.Rollback();
            return (diff, replayed, inspected);
        }

        var receipt = new CommitReceipt(lineage!.BatchId, plan.Count, plan.HeldAggregates, diff);
        _audit.Write(connection, transaction, lineage, hash, receipt, stages);
        transaction.Commit();
        return (diff, receipt, inspected);
    }

    private (TargetDiff Diff, List<(string RecordSet, string Stage)> Stages) Write(SqlConnection connection, SqlTransaction transaction, PlanRecords plan)
    {
        var problems = new List<TargetProblem>();
        var diffs = new List<RecordSetDiff>();
        var stages = new List<(string RecordSet, string Stage)>();
        foreach (var (set, index) in plan.RecordSets.Select((set, index) => (set, index)))
        {
            if (!_bindings.TryGetValue(set, out var binding))
            {
                problems.Add(new TargetProblem(set, "", "", "TARGET_RECORD_SET_UNBOUND", $"The target has no table bound for record set '{set}'."));
                continue;
            }

            var parents = binding.ParentRecordSet is { } parent ? plan.Of(parent).ToList() : [];
            var outcome = new StagedRecordSet(connection, transaction, binding, index).Write(plan.Of(set), parents, problems);
            diffs.Add(outcome.Diff);
            stages.Add((set, outcome.Stage));
        }

        return (new TargetDiff(diffs) { Problems = problems }, stages);
    }

    private SqlConnection Open()
    {
        var connection = new SqlConnection(_options.ConnectionString);
        connection.Open();
        if (!_auditReady)
        {
            _audit.Ensure(connection);
            _auditReady = true;
        }

        return connection;
    }
}

/// <summary>A plan to write, and how to take its hash, which is only needed when it is committed under a lineage.</summary>
internal sealed record PlanToWrite(PlanRecords Records, Func<string> Hash);

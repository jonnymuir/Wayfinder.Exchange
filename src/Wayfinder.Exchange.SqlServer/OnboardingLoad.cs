using System.Security.Cryptography;
using System.Text;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.SqlServer;

/// <summary>
/// Loads an onboarding run into the new system's SQL Server database, bound by its mapping with no C#
/// bindings: each target table is the table of the same name, found again by its key. A reference to a table
/// whose ids the database generates is looked up by that table's key at load; an allocated or computed id is
/// written as it is. A dry run writes, runs the after-load checks and rolls back. A load commits only when
/// the run passed, the database found no problem, and every after-load check held.
/// </summary>
public static class OnboardingLoad
{
    public static DatabaseSchema ReadSchema(string connectionString, OnboardingMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        return SqlServerSchemaReader.Read(connectionString, mapping.Targets.Keys);
    }

    public static TargetOutcome Apply(OnboardingRun run, string connectionString, bool load, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Apply(new LoadInputs(run.Mapping, run.Onboarding, run.Record, run.Plan.Stream(), () => AuditLog.PlanHash(run.Plan.Records)), connectionString, load, at);
    }

    /// <summary>Loads a run kept on disk, as <see cref="Apply(OnboardingRun, string, bool, DateTimeOffset)"/> loads one held in memory.</summary>
    public static TargetOutcome Apply(OnboardingRunOnDisk run, string connectionString, bool load, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(run);
        var plan = run.Plan();
        return Apply(new LoadInputs(run.Mapping, run.Onboarding, run.Record, plan, () => AuditLog.PlanHash(plan.All())), connectionString, load, at);
    }

    /// <summary>What a load needs from a run.</summary>
    private sealed record LoadInputs(OnboardingMapping Mapping, OnboardingDefinition Onboarding, RunRecord Record, PlanRecords Plan, Func<string> PlanHash);

    private static TargetOutcome Apply(LoadInputs run, string connectionString, bool load, DateTimeOffset at)
    {
        var target = new SqlServerExchangeTarget(new SqlServerTargetOptions { ConnectionString = connectionString, Bindings = Bindings(run.Mapping) });
        var record = run.Record;
        var lineage = new BatchLineage(BatchId(record), record.Mapping.Key, record.Mapping.Version, record.Mapping.Hash, record.ExtractHash, at);
        var (diff, receipt, afterLoad) = target.Apply(
            new PlanToWrite(run.Plan, run.PlanHash),
            load ? lineage : null,
            (connection, transaction) => AfterLoadChecks.Run(connection, transaction, run.Onboarding.AfterLoad),
            (written, checks) => record.Passed && written.Problems.Count == 0 && checks.All(check => check.Passed));
        return new TargetOutcome(lineage.BatchId, diff.RecordSets, diff.Problems, afterLoad, receipt is not null);
    }

    /// <summary>The same onboarding, mapping, source profile and extract always make the same batch, so loading it again changes nothing.</summary>
    private static string BatchId(RunRecord record)
    {
        var inputs = $"{record.Onboarding.Hash}\n{record.Mapping.Hash}\n{record.Source.Hash}\n{record.ExtractHash}";
        return $"{record.Onboarding.Key}@{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(inputs)))[..16]}";
    }

    internal static IReadOnlyList<SqlTableBinding> Bindings(OnboardingMapping mapping) => [.. mapping.Targets.Select(pair =>
    {
        var (name, table) = pair;
        var written = table.Columns.Keys.Concat(table.Id is { Generated: false } id ? [id.Column] : []);
        var foreignKeys = table.Columns
            .Where(c => TargetReferences.IsReference(c.Value, mapping.Targets, out var other, out _) && mapping.Targets[other].Id is { Generated: true })
            .ToDictionary(c => c.Key, c => ForeignKey(mapping, c.Value), StringComparer.Ordinal);
        return new SqlTableBinding
        {
            RecordSet = name,
            Table = name,
            KeyColumn = table.Key,
            Columns = written.ToDictionary(c => c, c => c, StringComparer.Ordinal),
            ForeignKeys = foreignKeys,
        };
    })];

    private static SqlForeignKey ForeignKey(OnboardingMapping mapping, string reference)
    {
        TargetReferences.IsReference(reference, mapping.Targets, out var other, out _);
        var referenced = mapping.Targets[other];
        return new SqlForeignKey(other, referenced.Key, referenced.Id!.Column);
    }
}

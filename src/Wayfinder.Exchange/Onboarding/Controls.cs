using System.Globalization;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>How a run reconciled with one of the incumbent's figures.</summary>
public sealed record ControlOutcome(string Name, string RecordSet, decimal Expected, decimal Actual, decimal Difference, bool Reconciled, string? Problem = null);

/// <summary>Counts and sums the records a load would write, against the package's control totals.</summary>
internal static class Controls
{
    public static IReadOnlyList<ControlOutcome> Reconcile(IEnumerable<ControlTotal> controls, CommitPlan plan) =>
        [.. controls.Select(control => Reconcile(control, plan.Records.Where(r => r.RecordSet == control.RecordSet).ToList()))];

    private static ControlOutcome Reconcile(ControlTotal control, List<PlannedRecord> records)
    {
        if (control.Rows is { } rows)
        {
            return Outcome(control, rows, records.Count);
        }

        var values = records.Select(r => r.Values.GetValueOrDefault(control.Sum!)).ToList();
        var notNumbers = values.Count(value => value is not null and not decimal and not long and not int);
        var actual = values.Sum(value => value is decimal or long or int ? Convert.ToDecimal(value, CultureInfo.InvariantCulture) : 0m);
        return Outcome(control, control.Total!.Value, actual) with
        {
            Problem = notNumbers > 0 ? $"{notNumbers} values of {control.Sum} are not numbers." : null,
            Reconciled = notNumbers == 0 && actual == control.Total,
        };
    }

    private static ControlOutcome Outcome(ControlTotal control, decimal expected, decimal actual) =>
        new(control.Name, control.RecordSet, expected, actual, actual - expected, actual == expected);
}

using System.Globalization;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Checks an onboarding against its mapping and source profile: it supplies a file for each the profile
/// has, and each override, control, reconciliation and example names files, tables and columns that exist.
/// </summary>
internal static class OnboardingValidator
{
    public static IReadOnlyList<BlueprintDiagnostic> Validate(OnboardingDefinition onboarding, SourceProfile profile, OnboardingMapping mapping)
    {
        Check[] checks =
        [
            new(string.IsNullOrWhiteSpace(onboarding.Key), "ONBOARDING_KEY_MISSING", "key", "An onboarding needs a key."),
            new(onboarding.Version < 1, "ONBOARDING_VERSION_INVALID", "version", "An onboarding's version is a whole number from 1."),
            .. profile.Files.Keys.Where(f => !onboarding.Files.ContainsKey(f)).Select(f => new Check(true, "ONBOARDING_FILE_MISSING", "files", $"The source profile has a file '{f}', and the onboarding names no extract file for it.")),
            .. onboarding.Files.Keys.Where(f => !profile.Files.ContainsKey(f)).Select(f => new Check(true, "ONBOARDING_FILE_UNKNOWN", $"files.{f}", $"The source profile has no file '{f}'.")),
            .. onboarding.Overrides.SelectMany((o, i) => OverrideChecks(profile, o, $"overrides[{i}]")),
            .. onboarding.Controls.SelectMany((c, i) => ControlChecks(mapping, c, $"controls[{i}]")),
            .. onboarding.Reconcile.SelectMany((r, i) => ReconcileChecks(mapping, r, $"reconcile[{i}]")),
            .. onboarding.Examples.SelectMany((e, i) => ExampleChecks(profile, mapping, e, $"examples[{i}]")),
            .. onboarding.AfterLoad.Select((a, i) => new Check(string.IsNullOrWhiteSpace(a.Name) || !AfterLoadQuery.Reads(a.Sql), "AFTER_LOAD_INVALID", $"afterLoad[{i}]", "An after-load check has a name and one query that starts with SELECT or WITH.")),
        ];
        return Check.Failures(checks);
    }

    private static IEnumerable<Check> OverrideChecks(SourceProfile profile, PackageOverride item, string path)
    {
        if (!profile.Files.TryGetValue(item.File, out var file))
        {
            return [new(true, "OVERRIDE_FILE_UNKNOWN", $"{path}.file", $"The source profile has no file '{item.File}'.")];
        }

        return
        [
            new(file.Key is null, "OVERRIDE_FILE_UNKEYED", $"{path}.file", $"'{item.File}' has no key, so an override cannot find its row by business key."),
            new(string.IsNullOrWhiteSpace(item.Key), "OVERRIDE_KEY_MISSING", $"{path}.key", "An override names the business key of the row it changes."),
            new(!file.Columns.ContainsKey(item.Column), "OVERRIDE_COLUMN_UNKNOWN", $"{path}.column", $"'{item.File}' has no column '{item.Column}'."),
            new(string.IsNullOrWhiteSpace(item.Reason) || string.IsNullOrWhiteSpace(item.By), "OVERRIDE_REASON_MISSING", path, "An override says why (reason) and who decided it (by)."),
            new(!DateOnly.TryParseExact(item.On, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), "OVERRIDE_DATE_INVALID", $"{path}.on", "An override's date is the day it was decided, as yyyy-MM-dd."),
        ];
    }

    private static IEnumerable<Check> ControlChecks(OnboardingMapping mapping, ControlTotal control, string path)
    {
        var target = control.Rows ?? control.Sum?.Split('.')[0];
        var column = control.Sum?.Split('.').ElementAtOrDefault(1);
        var exists = target is not null && mapping.Targets.TryGetValue(target, out var table) && (column is null || HasColumn(table, column));
        return
        [
            new(string.IsNullOrWhiteSpace(control.Name) || (control.Rows is null) == (control.Sum is null), "CONTROL_INVALID", path, "A control has a name and either rows (a table) or sum (table.column)."),
            new(target is not null && !exists, "CONTROL_TARGET_UNKNOWN", path, $"The mapping has no target '{control.Rows ?? control.Sum}'."),
        ];
    }

    private static IEnumerable<Check> ReconcileChecks(OnboardingMapping mapping, Reconciliation item, string path)
    {
        var valid = mapping.Targets.TryGetValue(item.Target, out var table) && HasColumn(table, item.Sum) && Check.NamesIn(item.GroupBy) is { } names
            && names.All(name => HasColumn(table, name));
        return [new(string.IsNullOrWhiteSpace(item.Name) || !valid || item.Expect.Count == 0, "RECONCILE_INVALID", path,
            "A reconciliation has a name, a target table, a groupBy expression over its columns, a column to sum, and the expected sum for each group.")];
    }

    private static IEnumerable<Check> ExampleChecks(SourceProfile profile, OnboardingMapping mapping, WorkedExample example, string path)
    {
        var file = example.Source.Count == 1 ? example.Source.Keys.First() : null;
        var keyed = file is not null && profile.Files.GetValueOrDefault(file)?.Key is not null;
        var unknown = example.Expect.Where(e => !mapping.Targets.TryGetValue(e.Key, out var table) || table.From != file || e.Value.Keys.Any(c => !HasColumn(table, c)));
        return
        [
            new(string.IsNullOrWhiteSpace(example.Name) || !keyed || example.Expect.Count == 0, "EXAMPLE_INVALID", path, "An example has a name, one source row (a keyed file and its key), and what to expect."),
            new(keyed && unknown.Any(), "EXAMPLE_TARGET_UNKNOWN", $"{path}.expect", $"An expected table is not filled from '{file}', or has no such column."),
        ];
    }

    private static bool HasColumn(TargetTable table, string column) => table.Columns.ContainsKey(column) || table.Id?.Column == column;
}

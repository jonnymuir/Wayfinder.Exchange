using System.Globalization;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Checks a package against its blueprint before anything runs, and returns every problem at once:
/// each record set's source is one of the package's files, and each override and control names a
/// record set and column the blueprint has.
/// </summary>
public static class OnboardingPackageValidator
{
    /// <summary>One check: when <see cref="Fails"/>, the package has the problem.</summary>
    private readonly record struct Check(bool Fails, string Code, string Path, string Message);

    public static IReadOnlyList<BlueprintDiagnostic> Validate(OnboardingPackage package, MappingBlueprint blueprint)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(blueprint);
        Check[] checks =
        [
            new(string.IsNullOrWhiteSpace(package.Key), "PACKAGE_KEY_MISSING", "key", "A package needs a key."),
            new(package.Version < 1, "PACKAGE_VERSION_INVALID", "version", "A package's version is a whole number from 1."),
            new(package.Files.Count == 0, "PACKAGE_FILES_MISSING", "files", "A package names at least one file of the extract."),
            .. blueprint.RecordSets.Select(set => new Check(
                set.Source.Sheet is not { } name || !package.Files.ContainsKey(name), "PACKAGE_SOURCE_UNKNOWN", $"blueprint.recordSets.{set.Key}.source.sheet",
                $"Record set '{set.Key}' reads '{set.Source.Sheet}', which is not one of the package's files ({string.Join(", ", package.Files.Keys)}).")),
            .. package.Overrides.SelectMany((item, i) => OverrideChecks(item, blueprint, $"overrides[{i}]")),
            .. package.Controls.SelectMany((control, i) => ControlChecks(control, blueprint, $"controls[{i}]")),
        ];
        return [.. checks.Where(check => check.Fails).Select(check => new BlueprintDiagnostic(check.Code, check.Path, check.Message))];
    }

    private static IEnumerable<Check> OverrideChecks(PackageOverride item, MappingBlueprint blueprint, string path)
    {
        if (blueprint.RecordSets.Find(r => r.Key == item.RecordSet) is not { } set)
        {
            return [new(true, "OVERRIDE_RECORD_SET_UNKNOWN", $"{path}.recordSet", $"The blueprint has no record set '{item.RecordSet}'.")];
        }

        var dated = DateOnly.TryParseExact(item.On, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        return
        [
            new(set.RowKey is null, "OVERRIDE_RECORD_SET_UNKEYED", $"{path}.recordSet", $"Record set '{set.Key}' has no rowKey, so an override cannot find its row by business key."),
            new(string.IsNullOrWhiteSpace(item.Key), "OVERRIDE_KEY_MISSING", $"{path}.key", "An override names the business key of the row it changes."),
            new(!set.Columns.Exists(c => c.Key == item.Column), "OVERRIDE_COLUMN_UNKNOWN", $"{path}.column", $"Record set '{set.Key}' has no column '{item.Column}'."),
            new(string.IsNullOrWhiteSpace(item.Reason) || string.IsNullOrWhiteSpace(item.By), "OVERRIDE_REASON_MISSING", path, "An override says why (reason) and who decided it (by)."),
            new(!dated, "OVERRIDE_DATE_INVALID", $"{path}.on", "An override's date is the day it was decided, as yyyy-MM-dd."),
        ];
    }

    private static IEnumerable<Check> ControlChecks(ControlTotal control, MappingBlueprint blueprint, string path)
    {
        if (blueprint.RecordSets.Find(r => r.Key == control.RecordSet) is not { } set)
        {
            return [new(true, "CONTROL_RECORD_SET_UNKNOWN", $"{path}.recordSet", $"The blueprint has no record set '{control.RecordSet}'.")];
        }

        var countsRows = control is { Rows: not null, Sum: null, Total: null };
        var sums = control is { Rows: null, Sum: not null, Total: not null };
        var summable = set.Columns.Exists(c => c.Key == control.Sum && c.Type is ColumnType.Decimal or ColumnType.Integer) || set.Derived.Exists(d => d.Key == control.Sum);
        return
        [
            new(string.IsNullOrWhiteSpace(control.Name) || !(countsRows || sums), "CONTROL_INVALID", path, "A control has a name and either rows, or sum and total."),
            new(sums && !summable, "CONTROL_COLUMN_UNKNOWN", $"{path}.sum", $"Record set '{set.Key}' has no Decimal or Integer column, or derived value, '{control.Sum}'."),
        ];
    }
}

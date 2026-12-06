using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Checks a mapping against its source profile and the onboarding's constants: each table reads a file
/// the profile has, has a key among its columns and at most one way of identifying rows, and each column's
/// expression or reference reads only what it can see. Rules read only their table's columns and the
/// tables it references. References may not form a cycle.
/// </summary>
internal static class MappingValidator
{
    /// <summary>A target table being checked: where it is, the file it is filled from, and the names its expressions can see.</summary>
    private sealed record TableContext(OnboardingModel Model, string Path, SourceFile File, IReadOnlySet<string> Visible);

    public static IReadOnlyList<BlueprintDiagnostic> Validate(OnboardingModel model)
    {
        var (profile, mapping) = (model.Profile, model.Mapping);
        Check[] checks =
        [
            new(string.IsNullOrWhiteSpace(mapping.Key), "MAPPING_KEY_MISSING", "key", "A mapping needs a key."),
            new(mapping.Version < 1, "MAPPING_VERSION_INVALID", "version", "A mapping's version is a whole number from 1."),
            new(mapping.Targets.Count == 0, "MAPPING_TARGETS_MISSING", "targets", "A mapping fills at least one target table."),
            .. profile.Files.Where(f => f.Value.BelongsTo.Count > 1).Select(f => new Check(true, "SOURCE_BELONGS_TO_INVALID", $"source.files.{f.Key}.belongsTo", "A file belongs to at most one other file.")),
            .. mapping.Targets.SelectMany(t => TableChecks(model, t.Key, t.Value)),
            new(TargetReferences.HaveCycle(mapping.Targets), "TARGET_REFERENCE_CYCLE", "targets", "Target tables reference each other in a cycle, so no table can be written first."),
            .. mapping.Rules.SelectMany((rule, i) => RuleChecks(mapping, rule, $"rules[{i}]")),
        ];
        return Check.Failures(checks);
    }

    private static IEnumerable<Check> TableChecks(OnboardingModel model, string name, TargetTable table)
    {
        var path = $"targets.{name}";
        if (!model.Profile.Files.TryGetValue(table.From, out var file))
        {
            return [new(true, "TARGET_FROM_UNKNOWN", $"{path}.from", $"The source profile has no file '{table.From}'.")];
        }

        var context = new TableContext(model, path, file, VisibleNames(model, file));
        return
        [
            new(!table.Columns.ContainsKey(table.Key), "TARGET_KEY_UNKNOWN", $"{path}.key", $"'{table.Key}' is not one of {name}'s columns."),
            .. IdChecks(context, table),
            .. table.Columns.SelectMany(c => ColumnChecks(context, c.Key, c.Value)),
        ];
    }

    /// <summary>The file's columns, the onboarding's constants, and the columns of the file it belongs to as <c>file.column</c>.</summary>
    private static HashSet<string> VisibleNames(OnboardingModel model, SourceFile file) =>
        file.Columns.Keys.Concat(model.Onboarding.Constants.Keys)
            .Concat(file.BelongsTo.Keys.SelectMany(parent => model.Profile.Files.GetValueOrDefault(parent)?.Columns.Keys.Select(c => $"{parent}.{c}") ?? []))
            .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<Check> IdChecks(TableContext context, TargetTable table)
    {
        if (table.Id is not { } id)
        {
            return [];
        }

        var path = $"{context.Path}.id";
        return
        [
            new(!IsValid(id, table), "TARGET_ID_INVALID", path, "An id names its column (not also one of the table's columns) and exactly one of generated: true, allocate: guid, or expression."),
            .. id.Expression is { } expression ? Check.Expression(expression, context.Visible, path, "TARGET_EXPRESSION_INVALID", "TARGET_NAME_UNKNOWN") : [],
        ];
    }

    private static bool IsValid(TargetId id, TargetTable table)
    {
        var strategies = new[] { id.Generated, id.Allocate is not null, id.Expression is not null }.Count(chosen => chosen);
        return strategies == 1 && id.Allocate is null or "guid" && !string.IsNullOrWhiteSpace(id.Column) && !table.Columns.ContainsKey(id.Column);
    }

    private static IEnumerable<Check> ColumnChecks(TableContext context, string column, string expression)
    {
        var path = $"{context.Path}.columns.{column}";
        var targets = context.Model.Mapping.Targets;
        if (!TargetReferences.IsReference(expression, targets, out var other, out var by))
        {
            return Check.Expression(expression, context.Visible, path, "TARGET_EXPRESSION_INVALID", "TARGET_NAME_UNKNOWN");
        }

        var referencedFile = context.Model.Profile.Files.GetValueOrDefault(targets[other].From);
        return
        [
            new(referencedFile?.Key is null, "TARGET_REFERENCE_UNKEYED", path, $"{other} is filled from a file with no key, so its rows cannot be referenced."),
            new(!context.File.Columns.ContainsKey(by), "TARGET_REFERENCE_COLUMN_UNKNOWN", path, $"'{by}' is not a column of the file this table is filled from."),
        ];
    }

    private static IEnumerable<Check> RuleChecks(OnboardingMapping mapping, TargetRule rule, string path)
    {
        if (!mapping.Targets.TryGetValue(rule.On, out var table))
        {
            return [new(true, "RULE_TARGET_UNKNOWN", $"{path}.on", $"The mapping has no target table '{rule.On}'.")];
        }

        var visible = table.Columns.Keys.Concat(table.Id is { } id ? [id.Column] : [])
            .Concat(TargetReferences.Of(table, mapping.Targets).SelectMany(other => mapping.Targets[other].Columns.Keys.Select(c => $"{other}.{c}")))
            .ToHashSet(StringComparer.Ordinal);
        return
        [
            new(string.IsNullOrWhiteSpace(rule.Code), "RULE_CODE_MISSING", $"{path}.code", "A rule has a code."),
            .. Check.Expression(rule.Assert, visible, $"{path}.assert", "RULE_EXPRESSION_INVALID", "RULE_NAME_UNKNOWN"),
        ];
    }
}

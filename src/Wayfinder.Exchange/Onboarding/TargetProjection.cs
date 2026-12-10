using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Fills the new system's tables from the typed source rows. Tables are filled in the order their
/// references need. Each target row comes from one clean source row; its columns are calculation
/// expressions over that row, the rows it belongs to and the constants, or references to the row another
/// table made. Then the mapping's rules check it, and an aggregate (a root source row and everything
/// belonging to it) with any error anywhere is held whole. Source rows are read a table at a time and target
/// rows kept as they are made; only what other rows look up is held: the source rows other files belong to,
/// and the rows made for tables that others reference.
/// </summary>
internal sealed class TargetProjection(OnboardingModel model, SourceRows source, ExpressionRunner runner, SpillFolder? folder)
{
    private readonly SourceProfile profile = model.Profile;
    private readonly OnboardingMapping mapping = model.Mapping;

    private readonly Dictionary<string, Dictionary<string, SimulatedRow>> _sourceByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, TargetRow>?> _made = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<ColumnPlan>> _plans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlySet<string>> _resolvedAtLoad = new(StringComparer.Ordinal);
    private readonly KeyValuePair<string, object?>[] _constants = [.. model.Onboarding.Constants.Select(pair => KeyValuePair.Create(pair.Key, Constant(pair.Value)))];

    /// <summary>How a column is filled: a reference to the row another table made from the value in <see cref="By"/>, or an expression.</summary>
    private sealed record ColumnPlan(string Column, string Expression, string? Other, string? By)
    {
        /// <summary>A reference to a table whose ids the database generates: resolved, and checked, at load.</summary>
        public bool ResolvedAtLoad { get; init; }
    }

    public TargetRows Project()
    {
        IndexParents();
        var referenced = mapping.Targets.Values.SelectMany(table => TargetReferences.Of(table, mapping.Targets)).ToHashSet(StringComparer.Ordinal);
        var targets = new TargetRows(source.HeldAggregates);
        foreach (var name in TargetReferences.Order(mapping.Targets))
        {
            _made[name] = referenced.Contains(name) ? new Dictionary<string, TargetRow>(StringComparer.Ordinal) : null;
            FillTable(name, targets);
        }

        return targets;
    }

    /// <summary>Indexes by key the source rows of every file a table's file belongs to, the first row for each key.</summary>
    private void IndexParents()
    {
        var parents = mapping.Targets.Values.SelectMany(table => profile.Files[table.From].BelongsTo.Keys).ToHashSet(StringComparer.Ordinal);
        foreach (var file in parents.Where(file => profile.Files[file].Key is not null && source.RecordSets.Contains(file)))
        {
            var key = profile.Files[file].Key!;
            var rows = _sourceByKey[file] = new Dictionary<string, SimulatedRow>(StringComparer.Ordinal);
            foreach (var row in source.Rows(file).Where(row => BusinessKey.Text(row.Values.GetValueOrDefault(key)) is not null))
            {
                rows.TryAdd(BusinessKey.Text(row.Values[key])!, row);
            }
        }
    }

    /// <summary>Fills one table from its file's rows that passed, keeping each row as it is made.</summary>
    private void FillTable(string name, TargetRows targets)
    {
        var table = mapping.Targets[name];
        var kept = targets.Add(name, folder);
        foreach (var row in source.Rows(table.From).Where(row => row.Status is RowStatus.Clean or RowStatus.Warning))
        {
            var made = Fill(name, table, row);
            kept.Add(made);
            targets.Keyed(made);
            if (made.Status == RowStatus.Error)
            {
                targets.Failed(made.AggregateKey);
            }
        }

        targets.Filled(name);
    }

    /// <summary>The row being filled: its table, the source row it comes from, and the issues found so far.</summary>
    private sealed record Filling(string Table, SimulatedRow Row)
    {
        public List<SimulationIssue> Issues { get; } = [];

        public Dictionary<string, object?> Referenced { get; } = new(StringComparer.Ordinal);

        public void Add(string code, IssueSeverity severity, string message) => Issues.Add(new SimulationIssue(code, severity, message, Cell: Row.RowKey));
    }

    private TargetRow Fill(string name, TargetTable table, SimulatedRow row)
    {
        var filling = new Filling(name, row);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var scope = SourceScope(table.From, row);
        var plan = PlanOf(name, table);
        foreach (var column in plan)
        {
            values[column.Column] = column.Other is { } other
                ? Reference(filling, column.Column, other, row.Values.GetValueOrDefault(column.By!))
                : Evaluate(filling, column.Column, column.Expression, scope);
        }

        var id = Id(filling, table, values, scope);
        var key = BusinessKey.Text(values.GetValueOrDefault(table.Key));
        if (key is null)
        {
            filling.Add("TARGET_KEY_BLANK", IssueSeverity.Error, $"{name}.{table.Key} is blank, so the row could not be found again.");
        }

        CheckRules(filling, values);
        CheckValues(filling, values);
        var target = new TargetRow(name, key ?? row.RowKey, id, values, row.RowKey, row.AggregateKey, StatusOf(filling.Issues), filling.Issues, row.Corrections ?? []);
        Remember(name, table, row, target);
        return target;
    }

    /// <summary>Keeps a row made for a table others reference, by the key of the source row it came from.</summary>
    private void Remember(string name, TargetTable table, SimulatedRow row, TargetRow target)
    {
        if (_made[name] is not { } made || profile.Files[table.From].Key is not { } fromKey)
        {
            return;
        }

        if (BusinessKey.Text(row.Values.GetValueOrDefault(fromKey)) is { } sourceKey)
        {
            made.TryAdd(sourceKey, target);
        }
    }

    private IReadOnlyList<ColumnPlan> PlanOf(string name, TargetTable table)
    {
        if (!_plans.TryGetValue(name, out var plan))
        {
            plan = _plans[name] = [.. table.Columns.Select(pair => TargetReferences.IsReference(pair.Value, mapping.Targets, out var other, out var by)
                ? new ColumnPlan(pair.Key, pair.Value, other, by) { ResolvedAtLoad = mapping.Targets[other].Id is { Generated: true } }
                : new ColumnPlan(pair.Key, pair.Value, null, null))];
            _resolvedAtLoad[name] = plan.Where(column => column.ResolvedAtLoad).Select(column => column.Column).ToHashSet(StringComparer.Ordinal);
        }

        return plan;
    }

    /// <summary>A constant as an expression reads it: a number when it is one, otherwise text.</summary>
    private static object? Constant(string value) =>
        decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : value;

    private Dictionary<string, object?> SourceScope(string file, SimulatedRow row)
    {
        var scope = new Dictionary<string, object?>(row.Values, StringComparer.Ordinal);
        foreach (var (name, value) in _constants)
        {
            scope[name] = value;
        }

        foreach (var (parent, column) in profile.Files[file].BelongsTo)
        {
            if (BusinessKey.Text(row.Values.GetValueOrDefault(column)) is { } key && _sourceByKey.GetValueOrDefault(parent)?.GetValueOrDefault(key) is { } parentRow)
            {
                scope[parent] = parentRow.Values;
            }
        }

        return scope;
    }

    private object? Reference(Filling filling, string column, string other, object? byValue)
    {
        var key = BusinessKey.Text(byValue);
        if (key is null || !_made[other]!.TryGetValue(key, out var target))
        {
            filling.Add("TARGET_REFERENCE_NOT_FOUND", IssueSeverity.Error, $"{filling.Table}.{column}: no {other} row was made from '{key}'.");
            return null;
        }

        filling.Referenced[other] = target.Values;
        var table = mapping.Targets[other];
        return table.Id switch
        {
            { Generated: true } => target.Key,
            { Column: var idColumn } => target.Values.GetValueOrDefault(idColumn),
            null => target.Values.GetValueOrDefault(table.Key),
        };
    }

    private object? Evaluate(Filling filling, string column, string expression, IReadOnlyDictionary<string, object?> scope)
    {
        var outcome = runner.Evaluate(expression, scope);
        if (outcome.Error is { } error)
        {
            filling.Add("TARGET_EXPRESSION_FAILED", IssueSeverity.Error, $"{filling.Table}.{column}: {error}");
        }

        return outcome.Value;
    }

    private string? Id(Filling filling, TargetTable table, Dictionary<string, object?> values, IReadOnlyDictionary<string, object?> scope)
    {
        object? id = table.Id switch
        {
            { Allocate: "guid" } => AllocatedIds.For(model.Onboarding.Key, filling.Table, BusinessKey.Text(values.GetValueOrDefault(table.Key)) ?? filling.Row.RowKey),
            { Expression: { } expression } => Evaluate(filling, table.Id.Column, expression, scope),
            _ => null,
        };
        if (id is not null)
        {
            values[table.Id!.Column] = id;
        }

        return BusinessKey.Text(id);
    }

    /// <summary>With the new system's schema, each value is checked against its column; a reference to a generated id is resolved, and checked, at load.</summary>
    private void CheckValues(Filling filling, Dictionary<string, object?> values)
    {
        if (model.Schema?.Table(filling.Table) is not { } schema)
        {
            return;
        }

        filling.Issues.AddRange(TargetValues.Problems(filling.Table, values, schema, _resolvedAtLoad[filling.Table]).Select(p => TargetValues.Issue(p, filling.Row.RowKey)));
    }

    private void CheckRules(Filling filling, Dictionary<string, object?> values)
    {
        var scope = new Dictionary<string, object?>(values, StringComparer.Ordinal);
        foreach (var (table, referencedValues) in filling.Referenced)
        {
            scope[table] = referencedValues;
        }

        foreach (var rule in mapping.Rules.Where(rule => rule.On == filling.Table))
        {
            var outcome = runner.Evaluate(rule.Assert, scope);
            if (outcome.Error is { } error)
            {
                filling.Add("TARGET_EXPRESSION_FAILED", IssueSeverity.Error, $"{filling.Table} rule {rule.Code}: {error}");
            }
            else if (outcome is { Evaluated: true, Value: false })
            {
                filling.Add(rule.Code, rule.Severity, rule.Message ?? $"{filling.Table}: {rule.Assert} is not true.");
            }
        }
    }

    private static RowStatus StatusOf(List<SimulationIssue> issues) =>
        issues.Any(i => i.Severity == IssueSeverity.Error) ? RowStatus.Error
        : issues.Count > 0 ? RowStatus.Warning
        : RowStatus.Clean;

}

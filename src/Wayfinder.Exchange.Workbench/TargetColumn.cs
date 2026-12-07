using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>One column of one target table in the mapping, as the workbench changes it.</summary>
public sealed record TargetColumn(string Table, string Column)
{
    internal IReadOnlyList<string> YamlPath => ["targets", Table, "columns", Column];

    internal IReadOnlyList<string> ColumnsPath => ["targets", Table, "columns"];

    /// <summary>Whether the mapping's text already has this column.</summary>
    internal bool IsIn(string mappingYaml) =>
        WorkspaceYaml.Deserialize<OnboardingMapping>(mappingYaml, "mapping").Targets.GetValueOrDefault(Table)?.Columns.ContainsKey(Column) == true;

    /// <summary>Where the column is in the mapping, as problems name it.</summary>
    public override string ToString() => $"targets.{Table}.columns.{Column}";
}

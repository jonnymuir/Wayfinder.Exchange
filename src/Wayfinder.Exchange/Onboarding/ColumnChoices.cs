using System.Globalization;
using System.Text.Json.Serialization;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>What a name in a column's expression is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ColumnChoiceKind>))]
public enum ColumnChoiceKind
{
    /// <summary>A column of the source row the table is made from.</summary>
    Field,

    /// <summary>A column of a row the source row belongs to, written <c>members.firstName</c>.</summary>
    ParentField,

    /// <summary>One of the onboarding's constants.</summary>
    Constant,

    /// <summary>The id of the row another target table made, written <c>people(memberNo)</c>.</summary>
    Reference,
}

/// <summary>One name a column's expression can use, as it is written, and what it is.</summary>
public sealed record ColumnChoice(string Name, ColumnChoiceKind Kind, string Detail);

/// <summary>
/// Everything a target table's columns can be filled from, besides the calculation language's own
/// functions: its source row's columns, the columns of the rows that row belongs to, the onboarding's
/// constants, and references to other target tables' rows. The workbench offers these as completions and
/// an authoring agent reads them, so neither has to guess a name.
/// </summary>
public static class ColumnChoices
{
    public static IReadOnlyList<ColumnChoice> For(string table, SourceProfile profile, OnboardingMapping mapping, OnboardingDefinition onboarding)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(onboarding);
        if (!mapping.Targets.TryGetValue(table, out var target) || !profile.Files.TryGetValue(target.From, out var file))
        {
            return [];
        }

        return
        [
            .. Fields(target.From, file, onboarding, ColumnChoiceKind.Field, prefix: ""),
            .. file.BelongsTo.Keys.Where(profile.Files.ContainsKey).SelectMany(parent =>
                Fields(parent, profile.Files[parent], onboarding, ColumnChoiceKind.ParentField, prefix: parent + ".")),
            .. onboarding.Constants.Select(constant => new ColumnChoice(constant.Key, ColumnChoiceKind.Constant, $"constant: {constant.Value}")),
            .. References(table, file, profile, mapping),
        ];
    }

    private static IEnumerable<ColumnChoice> Fields(string name, SourceFile file, OnboardingDefinition onboarding, ColumnChoiceKind kind, string prefix)
    {
        var where = onboarding.Files.TryGetValue(name, out var path) ? Path.GetFileName(path) : name;
        return file.Columns.Select(column => new ColumnChoice(
            prefix + column.Key,
            kind,
            string.Create(CultureInfo.InvariantCulture, $"{where}: {column.Value.Header} ({column.Value.Type})")));
    }

    /// <summary>
    /// <c>other(column)</c> for each other table whose source file is keyed by a column this row has, either
    /// by the same name or through the file it belongs to.
    /// </summary>
    private static IEnumerable<ColumnChoice> References(string table, SourceFile file, SourceProfile profile, OnboardingMapping mapping)
    {
        foreach (var (other, otherTarget) in mapping.Targets)
        {
            if (other == table || !profile.Files.TryGetValue(otherTarget.From, out var otherFile))
            {
                continue;
            }

            var column = file.BelongsTo.GetValueOrDefault(otherTarget.From)
                ?? (otherFile.Key is { } key && file.Columns.ContainsKey(key) ? key : null);
            if (column is not null)
            {
                yield return new ColumnChoice($"{other}({column})", ColumnChoiceKind.Reference, $"the {other} row for this row's {column}");
            }
        }
    }
}

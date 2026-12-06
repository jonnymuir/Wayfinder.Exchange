using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// An incumbent's format mapped onto the new system: each target table, column by column, how its rows
/// are identified, and the rules about what valid data is. Reused for every onboarding from that
/// incumbent into the new system.
/// </summary>
public sealed class OnboardingMapping
{
    public string Key { get; set; } = "";

    public int Version { get; set; }

    public string? Title { get; set; }

    /// <summary>The source profile, relative to this file.</summary>
    public string Source { get; set; } = "";

    /// <summary>Target table to how it is filled. Order does not matter: tables are written in the order their references need.</summary>
    public Dictionary<string, TargetTable> Targets { get; set; } = [];

    public List<TargetRule> Rules { get; set; } = [];
}

/// <summary>
/// One table of the new system. Each row comes from one row of <see cref="From"/>. Each column's value is
/// a calculation expression over that source row (and the rows it belongs to, as <c>members.firstName</c>)
/// and the onboarding's constants, or, written as <c>people(memberNo)</c>, the id of the row another
/// target table made from the source row with that key.
/// </summary>
public sealed class TargetTable
{
    public string From { get; set; } = "";

    /// <summary>The target column that finds a row again on a re-run.</summary>
    public string Key { get; set; } = "";

    public TargetId? Id { get; set; }

    public Dictionary<string, string> Columns { get; set; } = [];
}

/// <summary>
/// How the new system identifies a table's rows. Exactly one of: <see cref="Generated"/> (an identity,
/// sequence or default the database fills), <see cref="Allocate"/> <c>guid</c> (a GUID derived from the
/// onboarding, the table and the row's key, the same on every run), or <see cref="Expression"/>.
/// With no id, references use the table's key.
/// </summary>
public sealed class TargetId
{
    public string Column { get; set; } = "";

    public bool Generated { get; set; }

    public string? Allocate { get; set; }

    public string? Expression { get; set; }
}

/// <summary>A rule on a target table's rows, in the new system's terms. It may read a referenced table's row, as <c>people.date_of_birth</c>.</summary>
public sealed class TargetRule
{
    public string On { get; set; } = "";

    public string Code { get; set; } = "";

    public string Assert { get; set; } = "";

    public string? Message { get; set; }

    public IssueSeverity Severity { get; set; } = IssueSeverity.Error;
}

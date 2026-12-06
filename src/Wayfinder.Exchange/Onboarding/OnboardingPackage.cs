namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// An onboarding package: the script that turns an incumbent's extract into the host's data. It names
/// the extract's files, each a source the mapping blueprint's record sets read by name; the blueprint;
/// the overrides people decided on; and the incumbent's control totals a run must reconcile with.
/// Kept in version control next to its blueprint, so its history is the audit of the mapping.
/// </summary>
public sealed class OnboardingPackage
{
    public string Key { get; set; } = "";

    public int Version { get; set; }

    public string? Title { get; set; }

    /// <summary>Source name to file, relative to the package's folder. A record set's <c>source.sheet</c> names its file.</summary>
    public Dictionary<string, string> Files { get; set; } = [];

    /// <summary>The mapping blueprint, relative to the package's folder.</summary>
    public string Blueprint { get; set; } = "";

    public List<PackageOverride> Overrides { get; set; } = [];

    public List<ControlTotal> Controls { get; set; } = [];
}

/// <summary>
/// One value the incumbent holds wrongly, fixed by a decision rather than a rule: in a record set, the
/// row whose business key (its <c>rowKey</c> column, as the extract has it) is <see cref="Key"/>, the
/// column's raw value becomes <see cref="Value"/>. Keyed by business key, not row position, so it still
/// applies to a fresh extract. It is applied before mapping, like a person's correction, and the
/// lineage names who decided it.
/// </summary>
public sealed class PackageOverride
{
    public string RecordSet { get; set; } = "";

    public string Key { get; set; } = "";

    public string Column { get; set; } = "";

    /// <summary>The raw value to use, as the extract would have written it. Null or empty clears the cell.</summary>
    public string? Value { get; set; }

    /// <summary>Why: who confirmed it, and on what evidence.</summary>
    public string Reason { get; set; } = "";

    public string By { get; set; } = "";

    /// <summary>The date the decision was made, <c>yyyy-MM-dd</c>.</summary>
    public string On { get; set; } = "";
}

/// <summary>
/// A figure from the incumbent that a run must reconcile with, counted over the records a load would
/// write: either <see cref="Rows"/>, or the sum of <see cref="Sum"/> (a column or derived value) equal
/// to <see cref="Total"/>.
/// </summary>
public sealed class ControlTotal
{
    public string Name { get; set; } = "";

    public string RecordSet { get; set; } = "";

    public int? Rows { get; set; }

    public string? Sum { get; set; }

    public decimal? Total { get; set; }
}

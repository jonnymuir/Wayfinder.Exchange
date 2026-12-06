using Wayfinder.Models.ServiceDesign.Calculations;

namespace Wayfinder.Exchange.Blueprints;

/// <summary>
/// A versioned, declarative description of how one kind of source file maps into a target: its
/// record sets, their columns and rules, and the code lookups they share. Authored as YAML
/// (see <see cref="MappingBlueprintYaml"/>) and executed deterministically by the simulator.
/// </summary>
public sealed class MappingBlueprint
{
    public string Key { get; set; } = "";

    public int Version { get; set; }

    public string? Title { get; set; }

    public List<RecordSetDefinition> RecordSets { get; set; } = [];

    /// <summary>Code translations, keyed by lookup name. Each maps a source code to its target value.</summary>
    public Dictionary<string, LookupDefinition> Lookups { get; set; } = [];

    /// <summary>
    /// The function packs this blueprint's expressions call, each at a major version
    /// (<c>{ pack: uk, version: 1 }</c>). A pack function can only be called when its pack is listed
    /// here, and the host running the blueprint must have that pack at that version.
    /// </summary>
    public List<ServiceBlueprintCalculationRequirement> Requires { get; set; } = [];
}

/// <summary>
/// One table of rows in the source: a sheet of a workbook, or the whole of a CSV file. A record
/// set with a <see cref="Parent"/> is a child; one without is a root, and each root row and its
/// descendants form an aggregate that commits whole or not at all.
/// </summary>
public sealed class RecordSetDefinition
{
    public string Key { get; set; } = "";

    public RecordSetSource Source { get; set; } = new();

    /// <summary>The column holding this record set's business key. Required on any record set a child names as its parent.</summary>
    public string? RowKey { get; set; }

    public ParentLink? Parent { get; set; }

    public List<ColumnDefinition> Columns { get; set; } = [];

    /// <summary>Values computed from the row with calculation expressions, in declaration order.</summary>
    public List<DerivedDefinition> Derived { get; set; } = [];

    public List<RuleDefinition> Rules { get; set; } = [];

    public int? MinRows { get; set; }

    public int? MaxRows { get; set; }
}

public sealed class RecordSetSource
{
    /// <summary>The worksheet name. Omitted for a CSV source, which has a single unnamed sheet.</summary>
    public string? Sheet { get; set; }

    /// <summary>The 1-based row holding the column headers. Data starts on the row after it.</summary>
    public int HeaderRow { get; set; } = 1;
}

public sealed class ParentLink
{
    public string RecordSet { get; set; } = "";

    /// <summary>The column in this record set whose value matches the parent's <see cref="RecordSetDefinition.RowKey"/>.</summary>
    public string On { get; set; } = "";
}

public sealed class ColumnDefinition
{
    /// <summary>The name expressions, rules and the output use for this column.</summary>
    public string Key { get; set; } = "";

    /// <summary>The exact header text in the source. Matching is ordinal after trimming surrounding whitespace.</summary>
    public string Header { get; set; } = "";

    public ColumnType Type { get; set; } = ColumnType.Text;

    public bool Required { get; set; }

    /// <summary>Exact date formats (invariant culture) for a <see cref="ColumnType.Date"/> column. <c>excel-serial</c> accepts a workbook's stored day number.</summary>
    public List<string> Formats { get; set; } = [];

    /// <summary>A regular expression the whole raw value must match, checked before typing.</summary>
    public string? Pattern { get; set; }

    /// <summary>A lookup name. The raw value is translated through it before typing.</summary>
    public string? Lookup { get; set; }

    public LookupFallback OnUnmapped { get; set; } = LookupFallback.Quarantine;

    /// <summary>The value used when <see cref="OnUnmapped"/> is <see cref="LookupFallback.Default"/>.</summary>
    public string? Default { get; set; }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name",
    Justification = "These names are the blueprint's YAML vocabulary for column types, read by authors and agents.")]
public enum ColumnType
{
    Text,
    Integer,
    Decimal,
    Boolean,
    Date,
}

/// <summary>What happens when a raw value has no entry in the column's lookup.</summary>
public enum LookupFallback
{
    /// <summary>The row becomes an exception for a person to resolve.</summary>
    Quarantine,

    /// <summary>The column's declared default is used, and the row carries a warning saying so.</summary>
    Default,

    /// <summary>The whole batch is rejected: an unknown code means the file or the lookup is wrong.</summary>
    Fail,
}

public sealed class LookupDefinition
{
    public Dictionary<string, string> Values { get; set; } = [];
}

public sealed class DerivedDefinition
{
    public string Key { get; set; } = "";

    /// <summary>A Wayfinder calculation expression over the row's columns, earlier derived values and <c>parent.*</c>.</summary>
    public string Expression { get; set; } = "";
}

public sealed class RuleDefinition
{
    /// <summary>A stable, machine-readable reason code reported when the rule fails.</summary>
    public string Code { get; set; } = "";

    /// <summary>A Wayfinder calculation expression that must be true for the row to pass.</summary>
    public string Assert { get; set; } = "";

    public string Message { get; set; } = "";

    public IssueSeverity Severity { get; set; } = IssueSeverity.Error;
}

public enum IssueSeverity
{
    Warning,
    Error,
}

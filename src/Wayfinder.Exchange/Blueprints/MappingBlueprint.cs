namespace Wayfinder.Exchange.Blueprints;

/// <summary>
/// How an extract is read, compiled from its source profile: a record set per file, its columns, and the
/// code lookups they share. The simulator runs it deterministically over the extract.
/// </summary>
internal sealed class MappingBlueprint
{
    public string Key { get; set; } = "";

    public int Version { get; set; }

    public string? Title { get; set; }

    public List<RecordSetDefinition> RecordSets { get; set; } = [];

    /// <summary>Code translations, keyed by lookup name. Each maps a source code to its value.</summary>
    public Dictionary<string, LookupDefinition> Lookups { get; set; } = [];
}

/// <summary>
/// One file of the extract. A record set with a <see cref="Parent"/> is a child; one without is a root, and
/// each root row and its descendants form an aggregate that loads whole or not at all.
/// </summary>
internal sealed class RecordSetDefinition
{
    public string Key { get; set; } = "";

    public RecordSetSource Source { get; set; } = new();

    /// <summary>The column holding this record set's business key. Required on any record set a child names as its parent.</summary>
    public string? RowKey { get; set; }

    public ParentLink? Parent { get; set; }

    public List<ColumnDefinition> Columns { get; set; } = [];
}

internal sealed class RecordSetSource
{
    /// <summary>The sheet the rows are read from: the file's name, as the extract names it.</summary>
    public string? Sheet { get; set; }

    /// <summary>The 1-based row holding the column headers. Data starts on the row after it.</summary>
    public int HeaderRow { get; set; } = 1;
}

internal sealed class ParentLink
{
    public string RecordSet { get; set; } = "";

    /// <summary>The column in this record set whose value matches the parent's <see cref="RecordSetDefinition.RowKey"/>.</summary>
    public string On { get; set; } = "";
}

internal sealed class ColumnDefinition
{
    /// <summary>The name expressions and the output use for this column.</summary>
    public string Key { get; set; } = "";

    /// <summary>The exact header text in the source. Matching is ordinal after trimming surrounding whitespace.</summary>
    public string Header { get; set; } = "";

    public ColumnType Type { get; set; } = ColumnType.Text;

    public bool Required { get; set; }

    /// <summary>Exact date formats (invariant culture) for a <see cref="ColumnType.Date"/> column. <c>excel-serial</c> accepts a workbook's stored day number.</summary>
    public List<string> Formats { get; set; } = [];

    /// <summary>A regular expression the whole raw value must match, checked before typing.</summary>
    public string? Pattern { get; set; }

    /// <summary>A lookup name. The raw value is translated through it before typing; a code it does not hold is an error on the row.</summary>
    public string? Lookup { get; set; }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name",
    Justification = "These names are the source profile's YAML vocabulary for column types, read by authors and agents.")]
public enum ColumnType
{
    Text,
    Integer,
    Decimal,
    Boolean,
    Date,
}

internal sealed class LookupDefinition
{
    public Dictionary<string, string> Values { get; set; } = [];
}

public enum IssueSeverity
{
    Warning,
    Error,
}

using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// An incumbent system's export format: its files, each file's columns and how to read them, each
/// file's business key, and which file's rows belong to which. Written once per incumbent and reused
/// for every customer leaving it.
/// </summary>
public sealed class SourceProfile
{
    public string Key { get; set; } = "";

    public int Version { get; set; }

    public string? Title { get; set; }

    /// <summary>File name (as an onboarding names its files) to its format, parents before the files that belong to them.</summary>
    public Dictionary<string, SourceFile> Files { get; set; } = [];

    /// <summary>Code translations: lookup name to code to value.</summary>
    public Dictionary<string, Dictionary<string, string>> Lookups { get; set; } = [];
}

/// <summary>One file of the export.</summary>
public sealed class SourceFile
{
    /// <summary>The column holding the file's business key, if it has one. Overrides and references use it.</summary>
    public string? Key { get; set; }

    /// <summary>The file whose rows these belong to, and the column here holding that file's key: <c>{ members: memberNo }</c>.</summary>
    public Dictionary<string, string> BelongsTo { get; set; } = [];

    /// <summary>The 1-based row holding the headers.</summary>
    public int HeaderRow { get; set; } = 1;

    /// <summary>Column name to how it is read.</summary>
    public Dictionary<string, SourceColumn> Columns { get; set; } = [];
}

/// <summary>How one column is read: its header, its type and formats, a pattern, a lookup. A value is required unless it says otherwise.</summary>
public sealed class SourceColumn
{
    public string Header { get; set; } = "";

    public ColumnType Type { get; set; } = ColumnType.Text;

    public List<string> Formats { get; set; } = [];

    public string? Pattern { get; set; }

    public string? Lookup { get; set; }

    public bool Required { get; set; } = true;
}

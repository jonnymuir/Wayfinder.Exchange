using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>What the workbench shows: the onboarding, its sources and tables, the last run's checks and exceptions by code, or the problems stopping it running.</summary>
public sealed record WorkbenchView(
    Summary Onboarding,
    IReadOnlyList<SourceView> Sources,
    IReadOnlyList<TableView> Tables,
    CheckOutcomes? Checks,
    IReadOnlyDictionary<string, int> IssuesByCode,
    IReadOnlyList<ExceptionGroup> Exceptions,
    IReadOnlyList<BlueprintDiagnostic> Problems)
{
    /// <summary>When the extract is large: the run shown is of a sample of its members, and this says how many of how many.</summary>
    public SampleView? Sample { get; init; }

    /// <summary>The run as a reviewer approves it, and whether it is still the approved run; none when it could not run.</summary>
    public ApprovalView? Approval { get; init; }

    /// <summary>What changed since the run before the files last changed, and since the approved run; none when it could not run.</summary>
    public ChangesView? Changes { get; init; }

    /// <summary>Each worked example with every value it expects beside what the run gave.</summary>
    public IReadOnlyList<ExampleView> Examples { get; init; } = [];

    /// <summary>The fingerprint of the files this view shows, which the page compares with the workbench's to see a change on disk; none for a preview.</summary>
    public string? Fingerprint { get; init; }
}

/// <summary>A run of a sample: how many members it holds, of how many the extract has.</summary>
public sealed record SampleView(int Members, int Of);

/// <summary>Which onboarding, mapping and source profile, and whether the last run passed.</summary>
public sealed record Summary(string Key, int Version, string? Title, string Mapping, string Source, string MappingFile, bool Passed);

/// <summary>One extract file: its rows, and each column with whether anything in the mapping reads it.</summary>
public sealed record SourceView(string File, int Rows, IReadOnlyList<SourceColumnView> Columns);

/// <summary>One source column: how it is read (header, type, formats, pattern, lookup, whether required), and whether the mapping reads it.</summary>
public sealed record SourceColumnView(string Name, string Header, string Type, string? Lookup, bool Used)
{
    public IReadOnlyList<string> Formats { get; init; } = [];

    public string? Pattern { get; init; }

    public bool Required { get; init; } = true;

    /// <summary>The column's line in the source profile, for going to it in the YAML view.</summary>
    public int? Line { get; init; }
}

/// <summary>
/// One target table: where it is filled from, its key and id, its counts, each column, the required columns nothing
/// fills, a few sample rows, and every name its columns can use, which the expression editor offers as completions.
/// </summary>
public sealed record TableView(
    string Table,
    string From,
    string Key,
    string Id,
    int Rows,
    int WouldLoad,
    IReadOnlyList<ColumnView> Columns,
    IReadOnlyList<string> UnfilledRequired,
    IReadOnlyList<SampleRow> Samples,
    IReadOnlyList<ColumnChoice> Choices)
{
    /// <summary>The table's line in the mapping, for going to it in the YAML view.</summary>
    public int? Line { get; init; }

    /// <summary>With the new system's schema, every column the mapping does not fill yet, which adding a column offers.</summary>
    public IReadOnlyList<UnfilledColumn> Unfilled { get; init; } = [];
}

/// <summary>A new-system column the mapping does not fill: its name, its type in the database, and whether a load must give it a value.</summary>
public sealed record UnfilledColumn(string Name, string DatabaseType, bool Required);

/// <summary>One target column: its expression, what it reads, and the database column it goes in when the schema is known.</summary>
public sealed record ColumnView(string Name, string Expression, bool Reference, IReadOnlyList<string> Reads, string? DatabaseType, bool? Required)
{
    /// <summary>The column's line in the mapping, for going to it in the YAML view.</summary>
    public int? Line { get; init; }
}

/// <summary>A sample target row: its source row, status, values, and for each column the source values it read.</summary>
public sealed record SampleRow(
    string SourceRow,
    string Key,
    string Status,
    IReadOnlyDictionary<string, string?> Values,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> Inputs,
    IReadOnlyList<string> Issues);

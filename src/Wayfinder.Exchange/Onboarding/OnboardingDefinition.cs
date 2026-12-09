namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// One customer's onboarding: the mapping it uses, its extract's files, its constants, the overrides
/// people decided on, and the checks that prove the load is right. The job itself; nothing reuses it.
/// </summary>
public sealed class OnboardingDefinition
{
    public string Key { get; set; } = "";

    public int Version { get; set; }

    public string? Title { get; set; }

    /// <summary>The mapping, relative to this file.</summary>
    public string Mapping { get; set; } = "";

    /// <summary>The source profile's file name to this extract's file, relative to the extract folder.</summary>
    public Dictionary<string, string> Files { get; set; } = [];

    /// <summary>Values the mapping's expressions read by name, such as the new club's id. A value that reads as a number is a number.</summary>
    public Dictionary<string, string> Constants { get; set; } = [];

    public List<PackageOverride> Overrides { get; set; } = [];

    public List<ControlTotal> Controls { get; set; } = [];

    public List<Reconciliation> Reconcile { get; set; } = [];

    public List<WorkedExample> Examples { get; set; } = [];

    public List<AfterLoadCheck> AfterLoad { get; set; } = [];
}

/// <summary>
/// One value the incumbent holds wrongly, fixed by decision: in a file, the row whose business key is
/// <see cref="Key"/>, the column's raw value becomes <see cref="Value"/>. Keyed by business key, so it
/// still applies to a fresh or re-sorted extract; the row's lineage names who decided it and when.
/// </summary>
public sealed class PackageOverride
{
    public string File { get; set; } = "";

    public string Key { get; set; } = "";

    public string Column { get; set; } = "";

    public string? Value { get; set; }

    public string Reason { get; set; } = "";

    public string By { get; set; } = "";

    /// <summary>The day it was decided, <c>yyyy-MM-dd</c>.</summary>
    public string On { get; set; } = "";
}

/// <summary>A figure from the incumbent: the rows a target table would load, or the sum of <c>table.column</c>.</summary>
public sealed class ControlTotal
{
    public string Name { get; set; } = "";

    public string? Rows { get; set; }

    public string? Sum { get; set; }

    public decimal Expect { get; set; }
}

/// <summary>A target table's loaded rows grouped by an expression, each group's sum of a column against the incumbent's figures.</summary>
public sealed class Reconciliation
{
    public string Name { get; set; } = "";

    public string Target { get; set; } = "";

    public string GroupBy { get; set; } = "";

    public string Sum { get; set; } = "";

    public Dictionary<string, decimal> Expect { get; set; } = [];
}

/// <summary>A worked example: the source row with this key, and the values each target table should load from it.</summary>
public sealed class WorkedExample
{
    public string Name { get; set; } = "";

    /// <summary>One entry: file name to business key.</summary>
    public Dictionary<string, string> Source { get; set; } = [];

    /// <summary>Target table to column to the expected value, written as the result writes it (dates as yyyy-MM-dd).</summary>
    public Dictionary<string, Dictionary<string, string>> Expect { get; set; } = [];
}

/// <summary>A query run against the target after a load, and the single value it must return.</summary>
public sealed class AfterLoadCheck
{
    public string Name { get; set; } = "";

    public string Sql { get; set; } = "";

    public decimal Expect { get; set; }
}

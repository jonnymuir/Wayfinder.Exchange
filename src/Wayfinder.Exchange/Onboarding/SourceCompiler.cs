using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Turns a source profile into the record sets the simulator runs: a record set per file, reading the
/// sheet named after it, keyed by the file's key, a child of the file it belongs to. Reading, typing,
/// lookups, overrides and cell lineage then work exactly as they do for any blueprint.
/// </summary>
internal static class SourceCompiler
{
    public static MappingBlueprint Compile(SourceProfile profile) => new()
    {
        Key = profile.Key,
        Version = profile.Version,
        Title = profile.Title,
        Lookups = profile.Lookups.ToDictionary(pair => pair.Key, pair => new LookupDefinition { Values = pair.Value }, StringComparer.Ordinal),
        RecordSets = [.. profile.Files.Select(file => RecordSet(file.Key, file.Value))],
    };

    private static RecordSetDefinition RecordSet(string name, SourceFile file) => new()
    {
        Key = name,
        Source = new RecordSetSource { Sheet = name, HeaderRow = file.HeaderRow },
        RowKey = file.Key,
        Parent = file.BelongsTo.Count == 0 ? null : new ParentLink { RecordSet = file.BelongsTo.First().Key, On = file.BelongsTo.First().Value },
        Columns = [.. file.Columns.Select(column => new ColumnDefinition
        {
            Key = column.Key,
            Header = column.Value.Header,
            Type = column.Value.Type,
            Required = column.Value.Required,
            Formats = column.Value.Formats,
            Pattern = column.Value.Pattern,
            Lookup = column.Value.Lookup,
        })],
    };
}

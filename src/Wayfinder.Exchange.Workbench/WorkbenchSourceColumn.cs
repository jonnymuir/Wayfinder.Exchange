using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>How a source column is to be read: its header, type, formats, pattern, lookup, and whether a value is required.</summary>
public sealed record SourceColumnEdit(string Header, string Type, IReadOnlyList<string>? Formats, string? Pattern, string? Lookup, bool Required);

/// <summary>
/// Writes how a source column is read into the source profile's text, as one flow mapping in place of the column's
/// value, so its line changes and nothing else does. Only what differs from the defaults is written: a type other
/// than Text, formats, a pattern, a lookup, and <c>required: false</c>.
/// </summary>
internal static class WorkbenchSourceColumn
{
    public static (string? Yaml, BlueprintDiagnostic? Refused) Apply(string sourceYaml, string file, string column, SourceColumnEdit edit)
    {
        var where = $"files.{file}.columns.{column}";
        if (string.IsNullOrWhiteSpace(edit.Header))
        {
            return (null, new BlueprintDiagnostic("SOURCE_COLUMN_REFUSED", where, "A column needs the header it is found under."));
        }

        if (!Enum.TryParse<ColumnType>(edit.Type, ignoreCase: false, out var type) || !Enum.IsDefined(type))
        {
            return (null, new BlueprintDiagnostic("SOURCE_COLUMN_REFUSED", where, $"'{edit.Type}' is not a type: use {string.Join(", ", Enum.GetNames<ColumnType>())}."));
        }

        try
        {
            return (YamlNodeText.Replace(sourceYaml, ["files", file, "columns", column], YamlNodeText.FlowMapping(Entries(edit, type))), null);
        }
        catch (KeyNotFoundException ex)
        {
            return (null, new BlueprintDiagnostic("SOURCE_COLUMN_NOT_FOUND", where, ex.Message));
        }
    }

    private static IEnumerable<(string Key, string Yaml)> Entries(SourceColumnEdit edit, ColumnType type)
    {
        yield return ("header", YamlNodeText.Quote(edit.Header.Trim()));
        if (type != ColumnType.Text)
        {
            yield return ("type", type.ToString());
        }

        if (edit.Formats?.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).ToList() is { Count: > 0 } formats)
        {
            yield return ("formats", YamlNodeText.FlowList(formats));
        }

        if (!string.IsNullOrWhiteSpace(edit.Pattern))
        {
            yield return ("pattern", YamlNodeText.Quote(edit.Pattern));
        }

        if (!string.IsNullOrWhiteSpace(edit.Lookup))
        {
            yield return ("lookup", YamlNodeText.Quote(edit.Lookup.Trim()));
        }

        if (!edit.Required)
        {
            yield return ("required", "false");
        }
    }
}

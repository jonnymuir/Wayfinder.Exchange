using System.Text.Encodings.Web;
using System.Text.Json;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Writes a run's result a row at a time, as the same JSON <see cref="OnboardingResult.ToJson"/> gives for the
/// result held in memory, so a result of any size is written without holding it.
/// </summary>
internal static class ResultWriter
{
    public static void Write(Stream stream, string onboardingKey, SourceRows sources, TargetRows targets)
    {
        var options = OnboardingResult.Options;
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" });
        json.WriteStartObject();
        json.WriteString("onboardingKey", onboardingKey);
        json.WriteStartObject("sources");
        json.WriteString("blueprintKey", sources.BlueprintKey);
        json.WriteNumber("blueprintVersion", sources.BlueprintVersion);
        json.WriteString("blueprintHash", sources.BlueprintHash);
        json.WriteString("sourceFileHash", sources.SourceFileHash);
        json.WritePropertyName("status");
        JsonSerializer.Serialize(json, sources.Status, options);
        json.WritePropertyName("batchIssues");
        JsonSerializer.Serialize(json, sources.BatchIssues, options);
        json.WritePropertyName("summary");
        JsonSerializer.Serialize(json, sources.Summary, options);
        json.WriteStartArray("recordSets");
        foreach (var set in sources.RecordSets)
        {
            Table(json, "key", set, sources.Rows(set));
        }

        json.WriteEndArray();
        json.WriteEndObject();
        json.WriteStartArray("targets");
        foreach (var table in targets.Tables)
        {
            Table(json, "table", table, targets.Rows(table));
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    /// <summary>One record set or table: its name and its rows, each written and let go.</summary>
    private static void Table<T>(Utf8JsonWriter json, string nameProperty, string name, IEnumerable<T> rows)
    {
        json.WriteStartObject();
        json.WriteString(nameProperty, name);
        json.WriteStartArray("rows");
        foreach (var row in rows)
        {
            JsonSerializer.Serialize(json, row, OnboardingResult.Options);
            if (json.BytesPending > 1 << 16)
            {
                json.Flush();
            }
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }
}

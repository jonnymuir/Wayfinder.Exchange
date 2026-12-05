using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Writes a <see cref="SimulationResult"/> as JSON. Property, row and issue order are fixed, and
/// numbers and dates are written invariantly, so equal results are byte-identical.
/// </summary>
public static class SimulationResultJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        // A result is a data file, never written into a page as-is: a consumer that renders it
        // encodes for its own context. Relaxed escaping keeps quotes and £ readable in reviews.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        NewLine = "\n",
    };

    public static string Serialize(SimulationResult result) => JsonSerializer.Serialize(result, Options);
}

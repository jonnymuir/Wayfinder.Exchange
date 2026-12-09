using System.ComponentModel;
using System.Reflection;
using ModelContextProtocol.Server;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Mcp;

/// <summary>The authoring guide, served from the same markdown the repo documents, so an agent with no checkout can read it.</summary>
[McpServerResourceType]
public static class ExchangeAuthoringResources
{
    [McpServerResource(Name = "onboarding", UriTemplate = "exchange-docs://onboarding", Title = "Onboarding", MimeType = "text/markdown")]
    [Description("Onboarding from an incumbent system: the workspace, source profiles, mappings onto the new system's tables (expressions, references, ids, rules), onboardings (overrides, controls, reconciliations, examples, after-load checks), runs, comparing runs, loading, and every code.")]
    public static string Onboarding() => ReadEmbeddedDoc("onboarding.md");

    [McpServerResource(Name = "calculation-language", UriTemplate = "exchange-docs://calculation-language", Title = "The calculation language", MimeType = "text/markdown")]
    [Description("The Wayfinder calculation language every mapping column and rule is written in: grammar, numbers, text and dates, every function, code tables and lookup, and errors. Written for Wayfinder service blueprints; in a mapping, a column's expression is the same language over the source row.")]
    public static string CalculationLanguage() => CalculationLanguageGuide.Markdown;

    private static string ReadEmbeddedDoc(string fileName)
    {
        var resourceName = $"{typeof(ExchangeAuthoringResources).Namespace}.docs.{fileName}";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded doc '{resourceName}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

using System.ComponentModel;
using System.Reflection;
using ModelContextProtocol.Server;

namespace Wayfinder.Exchange.Mcp;

/// <summary>The authoring guide, served from the same markdown the repo documents, so an agent with no checkout can read it.</summary>
[McpServerResourceType]
public static class ExchangeAuthoringResources
{
    [McpServerResource(Name = "mapping-blueprints", UriTemplate = "exchange-docs://mapping-blueprints", Title = "Mapping blueprints", MimeType = "text/markdown")]
    [Description("The mapping blueprint reference: shape, record sets, columns, derived values and rules, aggregates, the result, corrections, every issue code, and what is not yet supported.")]
    public static string MappingBlueprints() => ReadEmbeddedDoc("mapping-blueprints.md");

    [McpServerResource(Name = "onboarding", UriTemplate = "exchange-docs://onboarding", Title = "Onboarding", MimeType = "text/markdown")]
    [Description("Onboarding from an incumbent system: the workspace, source profiles, mappings onto the new system's tables (expressions, references, ids, rules), onboardings (overrides, controls, reconciliations, examples, after-load checks), runs, comparing runs, loading, and every code.")]
    public static string Onboarding() => ReadEmbeddedDoc("onboarding.md");

    private static string ReadEmbeddedDoc(string fileName)
    {
        var resourceName = $"{typeof(ExchangeAuthoringResources).Namespace}.docs.{fileName}";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded doc '{resourceName}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

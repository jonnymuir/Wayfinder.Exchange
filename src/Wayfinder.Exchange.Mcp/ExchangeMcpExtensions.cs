using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Mcp;

/// <summary>Registers and maps the Exchange authoring tools as MCP over HTTP, in the host's own process.</summary>
public static class ExchangeMcpExtensions
{
    public const string Instructions =
        "These tools onboard data from an incumbent system into a new one. Read exchange-docs://onboarding first. " +
        "In the host's workspace: profile_extract shows the extract's files and how they join; inspect_target_schema shows " +
        "the new system's tables. Write a source profile (the extract's format), a mapping (the new system's tables column " +
        "by column) and an onboarding (files, constants, overrides, controls, examples) with write_workspace_file, then " +
        "run_onboarding until it passes, changing columns with set_target_column. Before writing or changing a column, " +
        "describe_target_table gives every name and function its expression can use; exchange-docs://calculation-language " +
        "is the language itself. For a single file, the older mapping " +
        "blueprint tools work as follows. Read exchange-docs://mapping-blueprints first. " +
        "Start from a sample file: profile_file shows its sheets, suggested header row and each column's kinds. " +
        "inspect_target_schema shows what the target holds. Write the blueprint YAML, then validate_mapping_blueprint " +
        "and simulate_mapping_blueprint until the only issues left are ones the data really has, and save it with a " +
        "higher version than any saved before. Values are masked unless the host allows raw values; the masks keep " +
        "each value's shape, which is enough to write patterns and date formats.";

    /// <summary>
    /// Registers the MCP server with these tools and resources. Saved blueprints go to an
    /// <see cref="IMappingBlueprintStore"/>, in memory unless the host registers its own.
    /// </summary>
    public static IServiceCollection AddExchangeMcp(this IServiceCollection services, Action<ExchangeMcpOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Configure(configure ?? (_ => { }));
        services.TryAddSingleton<IMappingBlueprintStore, InMemoryMappingBlueprintStore>();
        services.AddMcpServer(options => options.ServerInstructions = Instructions)
            .WithHttpTransport()
            .WithToolsFromAssembly(typeof(ExchangeAuthoringTools).Assembly)
            .WithResourcesFromAssembly(typeof(ExchangeAuthoringResources).Assembly);
        return services;
    }

    /// <summary>
    /// Maps the MCP endpoint. Deny by default: it requires an authenticated caller, or the named policy,
    /// and the host must pass <paramref name="allowAnonymous"/> to opt out, because its tools receive data
    /// files and can overwrite blueprints.
    /// </summary>
    public static IEndpointConventionBuilder MapExchangeMcp(
        this IEndpointRouteBuilder endpoints, string pattern = "/exchange/mcp", string? authorizationPolicy = null, bool allowAnonymous = false)
    {
        if (allowAnonymous && authorizationPolicy is not null)
        {
            throw new ArgumentException("authorizationPolicy and allowAnonymous: true contradict each other.", nameof(authorizationPolicy));
        }

        var endpoint = endpoints.MapMcp(pattern);
        if (allowAnonymous)
        {
            endpoint.AllowAnonymous();
        }
        else if (authorizationPolicy is null)
        {
            endpoint.RequireAuthorization();
        }
        else
        {
            endpoint.RequireAuthorization(authorizationPolicy);
        }

        return endpoint;
    }
}

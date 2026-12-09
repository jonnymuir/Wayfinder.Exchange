using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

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
        "is the language itself. Values are masked unless the host allows raw values; the masks keep each value's shape, " +
        "which is enough to write patterns and date formats.";

    /// <summary>Registers the MCP server with these tools and resources.</summary>
    public static IServiceCollection AddExchangeMcp(this IServiceCollection services, Action<ExchangeMcpOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Configure(configure ?? (_ => { }));
        services.AddMcpServer(options => options.ServerInstructions = Instructions)
            .WithHttpTransport()
            .WithToolsFromAssembly(typeof(OnboardingTools).Assembly)
            .WithResourcesFromAssembly(typeof(ExchangeAuthoringResources).Assembly);
        return services;
    }

    /// <summary>
    /// Maps the MCP endpoint. Deny by default: it requires an authenticated caller, or the named policy,
    /// and the host must pass <paramref name="allowAnonymous"/> to opt out, because its tools read the
    /// extract and write the workspace's files.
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

using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using Wayfinder.Exchange.Mcp;

namespace Wayfinder.Exchange.Tests.Mcp;

/// <summary>An in-memory host serving the Exchange MCP endpoint, authenticated when the request carries X-Test-User.</summary>
internal static class McpHost
{
    private sealed class HeaderAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.TryGetValue("X-Test-User", out var user)
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, user.ToString())], "Test")), "Test"))
                : AuthenticateResult.NoResult());
    }

    public static HttpClient Start(Action<ExchangeMcpOptions>? configure = null, Action<IServiceCollection>? services = null)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(s =>
                {
                    s.AddLogging();
                    s.AddRouting();
                    s.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, HeaderAuth>("Test", _ => { });
                    s.AddAuthorization();
                    s.AddExchangeMcp(configure);
                    services?.Invoke(s);
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(e => e.MapExchangeMcp());
                }))
            .Start();
        return host.GetTestClient();
    }

    public static Task<McpClient> ConnectAsync(HttpClient client)
    {
        client.DefaultRequestHeaders.Add("X-Test-User", "author");
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(client.BaseAddress!, "/exchange/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            client);
        return McpClient.CreateAsync(transport);
    }
}

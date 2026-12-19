using System.Net;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Tests.Mcp;

/// <summary>What the MCP endpoint gives any agent: the new system's schema when the host describes it, the onboarding guide, and nothing at all to a caller who has not signed in.</summary>
public class McpEndpointTests
{
    private static async Task<string> CallAsync(McpClient mcp, string tool)
    {
        var result = await mcp.CallToolAsync(tool, new Dictionary<string, object?>());
        result.IsError.Should().NotBe(true);
        return result.StructuredContent?.ToString() ?? result.Content.OfType<TextContentBlock>().Single().Text;
    }

    [Fact]
    public async Task The_new_systems_schema_is_listed_when_the_host_describes_it()
    {
        var host = McpHost.Start(services: s => s.AddSingleton<ITargetSchemaProvider>(new FixedTargetSchema(
            [new TargetTable("people", [new TargetColumn("member_number", "nvarchar(10)", true), new TargetColumn("email", "nvarchar(200)", false)])])));
        await using var mcp = await McpHost.ConnectAsync(host);

        (await CallAsync(mcp, "inspect_target_schema")).Should().Contain("member_number").And.Contain("nvarchar(10)");
    }

    [Fact]
    public async Task A_host_that_has_not_described_the_new_system_says_so()
    {
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start());

        (await CallAsync(mcp, "inspect_target_schema")).Should().Contain("NO_TARGET_SCHEMA");
    }

    [Fact]
    public async Task The_endpoint_refuses_an_unauthenticated_caller()
    {
        var response = await McpHost.Start().PostAsync("/exchange/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_onboarding_guide_is_a_resource()
    {
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start());

        var guide = await mcp.ReadResourceAsync("exchange-docs://onboarding");

        guide.Contents.OfType<TextResourceContents>().Single().Text.Should().Contain("## Codes");
    }
}

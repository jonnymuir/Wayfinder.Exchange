using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.Tests.Mcp;

/// <summary>
/// Phase 3's "done when": an agent goes from a sample file and the target schema to a saved blueprint
/// using only the MCP tools, and never sees a raw value unless the host allows it.
/// </summary>
public class AuthoringToolsTests
{
    private static readonly string Example = Path.Combine("examples", "contributions");
    private static readonly string Sample = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(Example, "contributions.csv")));
    private static readonly string Yaml = File.ReadAllText(Path.Combine(Example, "contributions.yaml"));

    private static async Task<string> CallAsync(McpClient mcp, string tool, Dictionary<string, object?> arguments)
    {
        var result = await mcp.CallToolAsync(tool, arguments);
        result.IsError.Should().NotBe(true);
        return result.StructuredContent?.ToString() ?? result.Content.OfType<TextContentBlock>().Single().Text;
    }

    [Fact]
    public async Task An_agent_profiles_a_sample_inspects_the_target_validates_simulates_and_saves_a_blueprint()
    {
        var client = McpHost.Start(services: s => s.AddSingleton<ITargetSchemaProvider>(new FixedTargetSchema(
            [new TargetTable("contributions", [new TargetColumn("member_ref", "varchar(7)", true), new TargetColumn("ni_number", "char(9)", true)])])));
        await using var mcp = await McpHost.ConnectAsync(client);

        var profile = await CallAsync(mcp, "profile_file", new() { ["fileName"] = "contributions.csv", ["contentBase64"] = Sample });
        profile.Should().Contain("\"suggestedHeaderRow\":3").And.Contain("AA999999A").And.NotContain("QQ123456A");

        (await CallAsync(mcp, "inspect_target_schema", new())).Should().Contain("ni_number");
        (await CallAsync(mcp, "validate_mapping_blueprint", new() { ["yaml"] = Yaml })).Should().Be("[]");

        var simulation = await CallAsync(mcp, "simulate_mapping_blueprint", new() { ["yaml"] = Yaml, ["fileName"] = "contributions.csv", ["contentBase64"] = Sample });
        using (var report = JsonDocument.Parse(simulation))
        {
            report.RootElement.GetProperty("summary").GetProperty("errorRows").GetInt32().Should().Be(4);
            report.RootElement.GetProperty("valuesMasked").GetBoolean().Should().BeTrue();
        }

        simulation.Should().Contain("AA99999A").And.NotContain("QQ12345C");

        (await CallAsync(mcp, "save_mapping_blueprint", new() { ["yaml"] = Yaml })).Should().Contain("monthly-contributions");
        (await CallAsync(mcp, "save_mapping_blueprint", new() { ["yaml"] = Yaml })).Should().Contain("VERSION_NOT_HIGHER");
        (await CallAsync(mcp, "read_mapping_blueprint", new() { ["key"] = "monthly-contributions" })).Should().Contain("monthly-contributions");
    }

    [Fact]
    public async Task Raw_values_are_refused_unless_the_host_allows_them()
    {
        await using var refused = await McpHost.ConnectAsync(McpHost.Start());
        await using var allowed = await McpHost.ConnectAsync(McpHost.Start(options => options.AllowRawValues = true));
        var arguments = new Dictionary<string, object?> { ["fileName"] = "contributions.csv", ["contentBase64"] = Sample, ["includeRawValues"] = true };

        (await CallAsync(refused, "profile_file", arguments)).Should().NotContain("QQ123456A");
        (await CallAsync(allowed, "profile_file", arguments)).Should().Contain("QQ123456A");
    }

    [Fact]
    public async Task An_invalid_blueprint_is_reported_with_its_codes_and_not_saved()
    {
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start());
        var broken = Yaml.Replace("key: monthly-contributions", "key: ''", StringComparison.Ordinal);

        (await CallAsync(mcp, "save_mapping_blueprint", new() { ["yaml"] = broken })).Should().Contain("KEY_MISSING");
        (await CallAsync(mcp, "list_mapping_blueprints", new())).Should().Be("[]");
    }

    [Fact]
    public async Task The_endpoint_refuses_an_unauthenticated_caller()
    {
        var response = await McpHost.Start().PostAsync("/exchange/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_authoring_guide_is_a_resource()
    {
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start());

        var guide = await mcp.ReadResourceAsync("exchange-docs://mapping-blueprints");

        guide.Contents.OfType<TextResourceContents>().Single().Text.Should().Contain("## Issue codes");
    }
}

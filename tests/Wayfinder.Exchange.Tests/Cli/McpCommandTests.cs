using System.Text.Json;
using AwesomeAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Cli;

/// <summary>
/// <c>wayfinder-exchange mcp</c> started the way an agent's host starts it: as a process, spoken to over its
/// standard input and output.
/// </summary>
public sealed class McpCommandTests
{
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-mcp-stdio");

    /// <summary>The CLI as it is built, in its own output folder with its own dependencies, as a user runs it.</summary>
    private static readonly string Cli = Path.Combine(
        AppContext.BaseDirectory.Replace(Path.Combine("tests", "Wayfinder.Exchange.Tests"), Path.Combine("src", "Wayfinder.Exchange.Cli"), StringComparison.Ordinal),
        "Wayfinder.Exchange.Cli.dll");

    private static Task<McpClient> StartAsync(params string[] args) =>
        McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "wayfinder-exchange",
            Command = "dotnet",
            Arguments = [Cli, "mcp", .. args],
        }));

    private static async Task<string> CallAsync(McpClient mcp, string tool, Dictionary<string, object?> arguments)
    {
        var result = await mcp.CallToolAsync(tool, arguments);
        result.IsError.Should().NotBe(true);
        return result.StructuredContent?.ToString() ?? result.Content.OfType<TextContentBlock>().Single().Text;
    }

    [Fact]
    public async Task An_agent_starts_the_server_and_runs_the_onboarding_with_values_masked()
    {
        await using var mcp = await StartAsync(_workspace);
        var arguments = new Dictionary<string, object?> { ["onboarding"] = ExampleWorkspace.Onboarding, ["includeRawValues"] = true };

        using var run = JsonDocument.Parse(await CallAsync(mcp, "run_onboarding", new() { ["onboarding"] = ExampleWorkspace.Onboarding }));
        var profile = await CallAsync(mcp, "profile_extract", arguments);

        run.RootElement.GetProperty("record").GetProperty("passed").GetBoolean().Should().BeTrue();
        profile.Should().NotContain("JC0001");
    }

    [Fact]
    public async Task The_operator_chooses_raw_values_and_where_the_extract_is()
    {
        var extract = ExampleWorkspace.MoveExtractOut(_workspace);
        await using var mcp = await StartAsync(_workspace, "--extract", extract, "--allow-raw-values");
        var arguments = new Dictionary<string, object?> { ["onboarding"] = ExampleWorkspace.Onboarding, ["includeRawValues"] = true };

        (await CallAsync(mcp, "profile_extract", arguments)).Should().Contain("JC0001");
    }

    [Theory]
    [InlineData("--target-env", "CLUB_TARGET")]
    [InlineData("--tables", "people")]
    public void A_target_needs_both_its_connection_and_the_tables_the_agent_may_see(params string[] options)
    {
        using var stderr = new StringWriter();

        CliApp.Run(["mcp", "workspace", .. options], TextWriter.Null, stderr).Should().Be(CliApp.Usage);
    }

    /// <summary>Time-limited, so a server that wrongly starts fails the test rather than serving for ever.</summary>
    [Fact(Timeout = 30_000)]
    public async Task A_folder_inside_a_workspace_is_not_the_workspace_and_is_refused_before_serving()
    {
        using var stderr = new StringWriter();

        (await Task.Run(() => CliApp.Run(["mcp", Path.Combine(_workspace, "onboardings")], TextWriter.Null, stderr))).Should().Be(CliApp.Failed);

        stderr.ToString().Should().Contain("WORKSPACE_NOT_FOUND");
    }
}

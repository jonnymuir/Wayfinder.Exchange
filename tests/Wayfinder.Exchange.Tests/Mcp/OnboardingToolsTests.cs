using System.Text.Json;
using AwesomeAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Mcp;

/// <summary>
/// Step 7's "done when": an agent works on the same workspace a person does, using only the tools: it sees
/// the extract and how its files join, writes and runs the onboarding, and changes a column, with values
/// masked unless the host allows raw ones.
/// </summary>
public sealed class OnboardingToolsTests
{
    private const string Onboarding = "onboardings/juggling-club/onboarding.yaml";
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-mcp");

    private Task<McpClient> ConnectAsync() => McpHost.ConnectAsync(McpHost.Start(options => options.WorkspaceRoot = _workspace));

    private static async Task<string> CallAsync(McpClient mcp, string tool, Dictionary<string, object?> arguments)
    {
        var result = await mcp.CallToolAsync(tool, arguments);
        result.IsError.Should().NotBe(true);
        return result.StructuredContent?.ToString() ?? result.Content.OfType<TextContentBlock>().Single().Text;
    }

    private string MappingFile => Path.Combine(_workspace, "incumbents", "oldclub", "mapping.yaml");

    [Fact]
    public async Task Profiling_the_extract_suggests_how_its_files_join_without_showing_any_values()
    {
        await using var mcp = await ConnectAsync();

        var profile = await CallAsync(mcp, "profile_extract", new() { ["onboarding"] = Onboarding });

        using var json = JsonDocument.Parse(profile);
        var joins = json.RootElement.GetProperty("joins").EnumerateArray().Select(j => $"{j.GetProperty("file")}.{j.GetProperty("column")} -> {j.GetProperty("keyFile")}.{j.GetProperty("keyColumn")} {j.GetProperty("matched")}/{j.GetProperty("filled")}").ToList();
        joins.Should().Contain(["addresses.Member No -> members.Member No 10/10", "payments.Member No -> members.Member No 12/12"]);
        profile.Should().NotContain("JC0001").And.NotContain("Fenwick").And.Contain("AA9999");
    }

    private static IEnumerable<string> FileNames(string profile)
    {
        using var json = JsonDocument.Parse(profile);
        return [.. json.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("name").GetString()!)];
    }

    [Fact]
    public async Task An_extract_is_profiled_before_its_onboarding_is_written_each_file_named_as_the_onboarding_will_name_it()
    {
        File.Delete(Path.Combine(_workspace, Onboarding));
        await using var mcp = await ConnectAsync();

        var profile = await CallAsync(mcp, "profile_extract", new() { ["onboarding"] = Onboarding });

        FileNames(profile).Should().Equal("addresses.csv", "members.csv", "payments.csv");
        profile.Should().Contain("Member No").And.NotContain("Fenwick");
    }

    [Fact]
    public async Task With_an_extract_folder_the_extract_is_profiled_without_naming_any_onboarding()
    {
        var extract = ExampleWorkspace.MoveExtractOut(_workspace);
        await using var withFolder = await McpHost.ConnectAsync(McpHost.Start(options => (options.WorkspaceRoot, options.ExtractFolder) = (_workspace, extract)));
        await using var without = await ConnectAsync();

        FileNames(await CallAsync(withFolder, "profile_extract", [])).Should().Equal("addresses.csv", "members.csv", "payments.csv");
        (await CallAsync(without, "profile_extract", [])).Should().Contain("NO_EXTRACT_FOLDER");
    }

    [Fact]
    public async Task A_file_that_is_not_there_is_named_within_the_workspace_and_says_nothing_of_the_machine()
    {
        await using var mcp = await ConnectAsync();

        var problem = await CallAsync(mcp, "run_onboarding", new() { ["onboarding"] = "onboardings/acme/onboarding.yaml" });

        problem.Should().Contain("NOT_FOUND").And.Contain("onboardings/acme/onboarding.yaml").And.NotContain(Path.GetFullPath(_workspace));
    }

    [Fact]
    public async Task Raw_values_are_refused_unless_the_host_allows_them()
    {
        await using var refused = await ConnectAsync();
        await using var allowed = await McpHost.ConnectAsync(McpHost.Start(options => (options.WorkspaceRoot, options.AllowRawValues) = (_workspace, true)));
        var arguments = new Dictionary<string, object?> { ["onboarding"] = Onboarding, ["includeRawValues"] = true };

        (await CallAsync(refused, "profile_extract", arguments)).Should().NotContain("JC0001");
        (await CallAsync(allowed, "profile_extract", arguments)).Should().Contain("JC0001");
    }

    [Fact]
    public async Task Running_the_onboarding_returns_its_record_and_nothing_that_would_not_load()
    {
        await using var mcp = await ConnectAsync();

        using var json = JsonDocument.Parse(await CallAsync(mcp, "run_onboarding", new() { ["onboarding"] = Onboarding }));

        json.RootElement.GetProperty("record").GetProperty("passed").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("notLoading").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task The_host_says_where_an_extract_kept_outside_the_workspace_is()
    {
        var extract = ExampleWorkspace.MoveExtractOut(_workspace);
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start(options => (options.WorkspaceRoot, options.ExtractFolder) = (_workspace, extract)));

        var profile = await CallAsync(mcp, "profile_extract", new() { ["onboarding"] = Onboarding });
        using var run = JsonDocument.Parse(await CallAsync(mcp, "run_onboarding", new() { ["onboarding"] = Onboarding }));

        profile.Should().Contain("Member No").And.Contain("payments");
        run.RootElement.GetProperty("record").GetProperty("passed").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Changing_a_column_writes_one_line_and_a_change_that_does_not_fit_writes_nothing()
    {
        await using var mcp = await ConnectAsync();
        var before = await File.ReadAllTextAsync(MappingFile);

        (await CallAsync(mcp, "set_target_column", new() { ["onboarding"] = Onboarding, ["table"] = "people", ["column"] = "first_name", ["expression"] = "upper(trim(firstName))" }))
            .Should().Contain("\"passed\":false", "Dev's example expects 'Dev'");
        var changed = await File.ReadAllTextAsync(MappingFile);
        changed.Should().Be(before.Replace("first_name:    trim(firstName)", "first_name:    upper(trim(firstName))", StringComparison.Ordinal));

        (await CallAsync(mcp, "set_target_column", new() { ["onboarding"] = Onboarding, ["table"] = "people", ["column"] = "first_name", ["expression"] = "trim(forename)" }))
            .Should().Contain("TARGET_NAME_UNKNOWN");
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(changed);
    }

    [Fact]
    public async Task An_agent_can_add_a_column_and_remove_it_again()
    {
        await using var mcp = await ConnectAsync();
        var before = await File.ReadAllTextAsync(MappingFile);

        (await CallAsync(mcp, "add_target_column", new() { ["onboarding"] = Onboarding, ["table"] = "people", ["column"] = "phone", ["expression"] = "'unknown'" }))
            .Should().Contain("\"passed\":true");
        (await File.ReadAllTextAsync(MappingFile)).Should().Contain("      phone: \"'unknown'\"");
        await CallAsync(mcp, "remove_target_column", new() { ["onboarding"] = Onboarding, ["table"] = "people", ["column"] = "phone" });

        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before);
    }

    [Fact]
    public async Task Only_yaml_inside_the_workspace_can_be_written()
    {
        await using var mcp = await ConnectAsync();

        (await CallAsync(mcp, "write_workspace_file", new() { ["path"] = "../escape.yaml", ["yaml"] = "a: 1" })).Should().Contain("WORKSPACE_PATH_OUTSIDE");
        (await CallAsync(mcp, "write_workspace_file", new() { ["path"] = "onboardings/juggling-club/extract/members.csv", ["yaml"] = "a: 1" })).Should().Contain("NOT_YAML");
        (await CallAsync(mcp, "write_workspace_file", new() { ["path"] = "incumbents/newclub/source.yaml", ["yaml"] = "key: newclub\nversion: 1\n" })).Should().Contain("incumbents/newclub/source.yaml");
        (await CallAsync(mcp, "read_workspace_file", new() { ["path"] = "incumbents/newclub/source.yaml" })).Should().Be("key: newclub\nversion: 1\n");
    }

    [Fact]
    public async Task Describing_a_table_gives_every_name_and_function_a_column_can_use()
    {
        await using var mcp = await ConnectAsync();

        var described = await CallAsync(mcp, "describe_target_table", new() { ["onboarding"] = Onboarding, ["table"] = "addresses" });

        using var json = JsonDocument.Parse(described);
        var root = json.RootElement;
        root.GetProperty("from").GetString().Should().Be("addresses");
        root.GetProperty("columns").GetProperty("postcode").GetString().Should().Be("upper(trim(postcode))");
        var names = root.GetProperty("names").EnumerateArray().Select(n => $"{n.GetProperty("kind")} {n.GetProperty("name")}").ToList();
        names.Should().Contain(["Field postcode", "ParentField members.firstName", "Constant clubId", "Reference people(memberNo)"]);
        var functions = root.GetProperty("functions").EnumerateArray().ToDictionary(f => f.GetProperty("signature").GetString()!, f => f.GetProperty("description").GetString());
        functions.Should().ContainKeys("trim(text)", "round(x, [places])", "coalesce(a, b, ...)", "parseDate(text, format)");
        functions["trim(text)"].Should().Be("Text without its surrounding spaces.");
        root.GetProperty("language").GetString().Should().Contain("exchange-docs://calculation-language");
    }

    [Fact]
    public async Task Describing_a_table_the_mapping_does_not_have_lists_the_ones_it_does()
    {
        await using var mcp = await ConnectAsync();

        (await CallAsync(mcp, "describe_target_table", new() { ["onboarding"] = Onboarding, ["table"] = "members" }))
            .Should().Contain("UNKNOWN_TABLE").And.Contain("people, memberships, addresses, payments");
    }

    [Fact]
    public async Task The_calculation_language_guide_is_served_to_agents()
    {
        await using var mcp = await ConnectAsync();

        var guide = await mcp.ReadResourceAsync("exchange-docs://calculation-language");

        guide.Contents.OfType<TextResourceContents>().Single().Text.Should().Contain("# The Wayfinder Calculation Language").And.Contain("`parseDate`");
    }

    [Fact]
    public async Task A_host_without_a_workspace_says_so()
    {
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start());

        (await CallAsync(mcp, "run_onboarding", new() { ["onboarding"] = Onboarding })).Should().Contain("NO_WORKSPACE");
    }

    [Fact]
    public async Task A_large_extract_runs_as_a_sample_and_says_so()
    {
        var workspace = Support.LargeWorkspace.Write();
        await using var mcp = await McpHost.ConnectAsync(McpHost.Start(options => options.WorkspaceRoot = workspace));

        using var json = JsonDocument.Parse(await CallAsync(mcp, "run_onboarding", new() { ["onboarding"] = Support.LargeWorkspace.Onboarding }));

        var sample = json.RootElement.GetProperty("sample");
        (sample.GetProperty("members").GetInt32(), sample.GetProperty("of").GetInt32()).Should().Be((1002, Support.LargeWorkspace.Members));
        json.RootElement.GetProperty("record").GetProperty("checks").GetProperty("controls").GetArrayLength().Should().Be(0);
        json.RootElement.GetProperty("record").GetProperty("passed").GetBoolean().Should().BeTrue();
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Tests.Support;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// The YAML view: the files an onboarding reads, saved as typed, never over a change made since they were
/// opened, and never as text that is not the file it should be.
/// </summary>
public sealed class WorkbenchFilesTests : IAsyncDisposable
{
    private const string Token = "test-token";
    private const string Mapping = "incumbents/oldclub/mapping.yaml";
    private readonly string _workspace = ExampleWorkspace.Copy("exchange-workbench-files");
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    public WorkbenchFilesTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        _app = builder.Build();
        _app.MapWorkbench(new WorkbenchSession(new WorkbenchSettings(Path.Combine(_workspace, ExampleWorkspace.Onboarding), 0), TimeProvider.System), Token);
        _app.StartAsync().GetAwaiter().GetResult();
        _client = _app.GetTestClient();
        _client.DefaultRequestHeaders.Add(WorkbenchEndpoints.TokenHeader, Token);
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private string MappingFile => Path.Combine(_workspace, "incumbents", "oldclub", "mapping.yaml");

    private async Task<JsonElement> FileAsync(string path) =>
        (await _client.GetFromJsonAsync<JsonElement>("/api/files")).EnumerateArray().Single(f => f.GetProperty("path").GetString() == path);

    private Task<HttpResponseMessage> SaveAsync(string path, string text, string baseHash) =>
        _client.PutAsJsonAsync("/api/files", new { path, text, baseHash });

    [Fact]
    public async Task It_lists_the_files_the_onboarding_reads_with_their_exact_text()
    {
        var files = await _client.GetFromJsonAsync<JsonElement>("/api/files");

        files.EnumerateArray().Select(f => (f.GetProperty("role").GetString(), f.GetProperty("path").GetString())).Should().Equal(
            ("workspace", "workspace.yaml"), ("onboarding", ExampleWorkspace.Onboarding), ("mapping", Mapping), ("source", "incumbents/oldclub/source.yaml"));
        (await FileAsync(Mapping)).GetProperty("text").GetString().Should().Be(await File.ReadAllTextAsync(MappingFile));
    }

    [Fact]
    public async Task A_save_writes_exactly_the_text_given_and_runs_again()
    {
        var mapping = await FileAsync(Mapping);
        var text = mapping.GetProperty("text").GetString()!.Replace("first_name:    trim(firstName)", "first_name:    upper(trim(firstName))  # shouted", StringComparison.Ordinal);

        var response = await SaveAsync(Mapping, text, mapping.GetProperty("hash").GetString()!);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(text);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        saved.GetProperty("view").GetProperty("tables")[0].GetProperty("samples")[0].GetProperty("values").GetProperty("first_name").GetString().Should().Be("ADA");
    }

    [Fact]
    public async Task A_save_over_a_change_made_since_the_file_was_opened_is_refused()
    {
        var mapping = await FileAsync(Mapping);
        await File.AppendAllTextAsync(MappingFile, "# an agent's change\n");

        var response = await SaveAsync(Mapping, "key: mine\n", mapping.GetProperty("hash").GetString()!);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await File.ReadAllTextAsync(MappingFile)).Should().EndWith("# an agent's change\n");
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("files").EnumerateArray()
            .Single(f => f.GetProperty("path").GetString() == Mapping).GetProperty("text").GetString().Should().EndWith("# an agent's change\n");
    }

    [Theory]
    [InlineData("key: [unclosed\n")]
    [InlineData("key: oldclub\nversoin: 1\n")]
    public async Task Text_that_is_not_a_mapping_is_refused_with_its_line_and_nothing_is_written(string text)
    {
        var before = await File.ReadAllTextAsync(MappingFile);

        var response = await SaveAsync(Mapping, text, (await FileAsync(Mapping)).GetProperty("hash").GetString()!);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("problems")[0];
        problem.GetProperty("code").GetString().Should().Be("YAML_INVALID");
        problem.GetProperty("path").GetString().Should().MatchRegex(@"^line [12]$");
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before);
    }

    [Theory]
    [InlineData("onboardings/juggling-club/extract/members.csv")]
    [InlineData("../outside.yaml")]
    public async Task Only_the_files_the_onboarding_reads_can_be_saved(string path)
    {
        var response = await SaveAsync(path, "key: x\n", "");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("problems")[0].GetProperty("code").GetString().Should().Be("FILE_NOT_EDITABLE");
    }

    [Fact]
    public async Task A_save_that_stops_the_onboarding_fitting_is_written_with_its_problem_on_its_line()
    {
        var mapping = await FileAsync(Mapping);
        var text = mapping.GetProperty("text").GetString()!.Replace("    key: member_number\n", "    key: membership_number\n", StringComparison.Ordinal);
        text.Should().NotBe(mapping.GetProperty("text").GetString());

        var response = await SaveAsync(Mapping, text, mapping.GetProperty("hash").GetString()!);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var problems = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("files").EnumerateArray()
            .Single(f => f.GetProperty("path").GetString() == Mapping).GetProperty("problems");
        var keyLine = text.Split('\n').ToList().FindIndex(l => l.Contains("key: membership_number", StringComparison.Ordinal)) + 1;
        problems.EnumerateArray().Select(p => p.GetProperty("line").GetInt32()).Should().Contain(keyLine);
    }

    [Fact]
    public async Task An_onboarding_broken_on_disk_shows_its_problem_instead_of_failing()
    {
        await File.WriteAllTextAsync(Path.Combine(_workspace, ExampleWorkspace.Onboarding), "key: juggling-club\nfiles: [\n");

        var view = await _client.GetFromJsonAsync<JsonElement>("/api/state");
        var onboarding = await FileAsync(ExampleWorkspace.Onboarding);

        view.GetProperty("problems")[0].GetProperty("code").GetString().Should().Be("YAML_INVALID");
        onboarding.GetProperty("problems")[0].GetProperty("line").GetInt32().Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData("targets.people.columns.first_name", 13)]
    [InlineData("targets.people.nothing", 6)]
    [InlineData("nowhere", null)]
    public void A_problem_path_points_at_its_line(string path, int? line)
    {
        WorkspaceFile.LineOf(File.ReadAllText(MappingFile), path).Should().Be(line);
    }
}

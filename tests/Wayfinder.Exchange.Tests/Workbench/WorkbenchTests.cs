using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Wayfinder.Exchange.Workbench;

namespace Wayfinder.Exchange.Tests.Workbench;

/// <summary>
/// The workbench shows the onboarding column by column with sample rows, and a column edit is written to the
/// mapping, changing that one value, only when the onboarding still fits. Only this machine, with the
/// session's token, can use it.
/// </summary>
public sealed class WorkbenchTests : IAsyncDisposable
{
    private const string Token = "test-token";
    private readonly string _workspace = CopyWorkspace();
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    public WorkbenchTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        _app = builder.Build();
        _app.MapWorkbench(new WorkbenchSession(Path.Combine(_workspace, "onboardings", "juggling-club", "onboarding.yaml"), null, TimeProvider.System), Token);
        _app.StartAsync().GetAwaiter().GetResult();
        _client = _app.GetTestClient();
        _client.DefaultRequestHeaders.Add(WorkbenchEndpoints.TokenHeader, Token);
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private string MappingFile => Path.Combine(_workspace, "incumbents", "oldclub", "mapping.yaml");

    private static string CopyWorkspace()
    {
        var source = Path.Combine("examples", "juggling-club");
        var target = Directory.CreateTempSubdirectory("exchange-workbench").FullName;
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return target;
    }

    private async Task<JsonElement> StateAsync() => await _client.GetFromJsonAsync<JsonElement>("/api/state");

    private Task<HttpResponseMessage> EditAsync(string table, string column, string expression) =>
        _client.PutAsJsonAsync($"/api/tables/{table}/columns/{column}", new { expression });

    private static JsonElement Table(JsonElement view, string name) => view.GetProperty("tables").EnumerateArray().Single(t => t.GetProperty("table").GetString() == name);

    [Fact]
    public async Task It_shows_each_column_with_what_fills_it_and_the_source_values_it_read()
    {
        var people = Table(await StateAsync(), "people");

        people.GetProperty("columns").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "first_name").GetProperty("expression").GetString().Should().Be("trim(firstName)");
        var ada = people.GetProperty("samples")[0];
        ada.GetProperty("inputs").GetProperty("first_name").GetProperty("firstName").GetString().Should().Be("Ada");
        ada.GetProperty("inputs").GetProperty("club_id").GetProperty("clubId").GetString().Should().Be("42");
        ada.GetProperty("values").GetProperty("member_number").GetString().Should().Be("JC0001");
    }

    [Fact]
    public async Task A_column_edit_changes_exactly_that_line_of_the_mapping_and_runs_again()
    {
        var before = await File.ReadAllTextAsync(MappingFile);

        var response = await EditAsync("people", "first_name", "upper(trim(firstName))");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before.Replace("first_name:    trim(firstName)", "first_name:    upper(trim(firstName))", StringComparison.Ordinal));
        var view = await response.Content.ReadFromJsonAsync<JsonElement>();
        Table(view, "people").GetProperty("samples")[0].GetProperty("values").GetProperty("first_name").GetString().Should().Be("ADA");
        view.GetProperty("checks").GetProperty("examples").EnumerateArray().Should().Contain(e => !e.GetProperty("passed").GetBoolean(), "Dev's example expects 'Dev'");
    }

    [Fact]
    public async Task An_edit_that_does_not_fit_is_refused_and_the_mapping_is_left_alone()
    {
        var before = await File.ReadAllTextAsync(MappingFile);

        var response = await EditAsync("people", "first_name", "trim(forename)");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("TARGET_NAME_UNKNOWN");
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before);
    }

    [Fact]
    public async Task A_source_column_nothing_reads_any_more_is_shown_as_unused()
    {
        (await EditAsync("people", "last_name", "'Unknown'")).EnsureSuccessStatusCode();

        var members = (await StateAsync()).GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("file").GetString() == "members");

        members.GetProperty("columns").EnumerateArray().Where(c => !c.GetProperty("used").GetBoolean()).Select(c => c.GetProperty("name").GetString()).Should().Equal("surname");
    }

    [Fact]
    public async Task A_column_can_be_added_after_the_last_one_and_removed_with_its_line()
    {
        var before = await File.ReadAllTextAsync(MappingFile);

        var added = await _client.PostAsJsonAsync("/api/tables/people/columns", new { name = "phone", expression = "'unknown'" });

        added.StatusCode.Should().Be(HttpStatusCode.OK);
        var withPhone = await File.ReadAllTextAsync(MappingFile);
        withPhone.Should().Be(before.Replace("      source_key:    memberNo\n", "      source_key:    memberNo\n      phone: \"'unknown'\"\n", StringComparison.Ordinal));
        Table(await added.Content.ReadFromJsonAsync<JsonElement>(), "people").GetProperty("samples")[0].GetProperty("values").GetProperty("phone").GetString().Should().Be("unknown");

        (await _client.DeleteAsync("/api/tables/people/columns/phone")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before);
    }

    [Fact]
    public async Task Adding_a_column_that_is_already_there_or_does_not_fit_leaves_the_mapping_alone()
    {
        var before = await File.ReadAllTextAsync(MappingFile);

        (await (await _client.PostAsJsonAsync("/api/tables/people/columns", new { name = "email", expression = "email" })).Content.ReadAsStringAsync()).Should().Contain("COLUMN_EDIT_REFUSED");
        (await (await _client.PostAsJsonAsync("/api/tables/people/columns", new { name = "phone", expression = "mobile" })).Content.ReadAsStringAsync()).Should().Contain("TARGET_NAME_UNKNOWN");
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before);
    }

    private Task<HttpResponseMessage> PreviewAsync(TargetColumn column, string expression) =>
        _client.PostAsJsonAsync($"/api/tables/{column.Table}/columns/{column.Column}/preview", new { expression });

    private static string? Sample(JsonElement table, string column) => table.GetProperty("samples")[0].GetProperty("values").GetProperty(column).GetString();

    [Fact]
    public async Task A_preview_shows_what_an_expression_would_give_and_writes_nothing()
    {
        var before = await File.ReadAllTextAsync(MappingFile);

        var preview = await PreviewAsync(new("addresses", "postcode"), "lower(postcode)");

        preview.StatusCode.Should().Be(HttpStatusCode.OK);
        var previewed = Table(await preview.Content.ReadFromJsonAsync<JsonElement>(), "addresses");
        Sample(previewed, "postcode").Should().Be(Sample(previewed, "postcode")!.ToLowerInvariant()).And.NotBe(Sample(Table(await StateAsync(), "addresses"), "postcode"));
        (await File.ReadAllTextAsync(MappingFile)).Should().Be(before);
    }

    [Fact]
    public async Task A_preview_of_a_column_the_mapping_does_not_have_yet_shows_it_as_added()
    {
        var preview = await PreviewAsync(new("people", "nickname"), "upper(firstName)");

        var people = Table(await preview.Content.ReadFromJsonAsync<JsonElement>(), "people");
        Sample(people, "nickname").Should().Be(Sample(people, "first_name")!.ToUpperInvariant());
        Table(await StateAsync(), "people").GetProperty("columns").EnumerateArray().Should().NotContain(c => c.GetProperty("name").GetString() == "nickname");
    }

    [Theory]
    [InlineData("upper(nosuch)", "nosuch")]
    [InlineData("town(", "TARGET_EXPRESSION_INVALID")]
    public async Task A_preview_of_an_expression_that_does_not_fit_says_why(string expression, string why)
    {
        var preview = await PreviewAsync(new("addresses", "town"), expression);

        (await preview.Content.ReadAsStringAsync()).Should().Contain(why);
        preview.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Each_table_offers_the_names_its_columns_can_use_for_the_expression_editor()
    {
        var choices = Table(await StateAsync(), "addresses").GetProperty("choices").EnumerateArray()
            .Select(c => $"{c.GetProperty("kind").GetString()} {c.GetProperty("name").GetString()}").ToList();

        choices.Should().Contain(["Field postcode", "ParentField members.surname", "Constant clubId", "Reference people(memberNo)"]);
    }

    [Fact]
    public async Task The_page_loads_wayfinders_expression_editor_which_the_workbench_serves_itself()
    {
        (await _client.GetStringAsync($"/?token={Token}")).Should().Contain("<script type=\"module\" src=\"/wayfinder-expression-editor.js\">");
        var editor = await _client.GetAsync("/wayfinder-expression-editor.js");

        editor.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
        (await editor.Content.ReadAsStringAsync()).Should().Contain("wayfinder-calculation-expression-editor");
    }

    [Fact]
    public async Task Only_this_machine_with_the_token_can_use_it()
    {
        using var anonymous = _app.GetTestClient();

        (await anonymous.GetAsync("/api/state")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anonymous.GetAsync($"/?token={Token}")).StatusCode.Should().Be(HttpStatusCode.OK);
        using var rebound = new HttpRequestMessage(HttpMethod.Get, $"/?token={Token}");
        rebound.Headers.Host = "attacker.example";
        (await anonymous.SendAsync(rebound)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}

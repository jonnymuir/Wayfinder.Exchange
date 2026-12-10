using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Wayfinder.Exchange.Workbench;

/// <summary>A changed expression for one column.</summary>
public sealed record ColumnEdit(string Expression);

/// <summary>A new column and what fills it.</summary>
public sealed record NewColumn(string Name, string Expression);

/// <summary>
/// The workbench's page and API. It answers only requests addressed to this machine (which stops a web page
/// elsewhere reaching it through DNS rebinding), the page only with the session's token in its address, and
/// the API only with that token in a header, so another site open in the same browser cannot use it.
/// </summary>
public static class WorkbenchEndpoints
{
    public const string TokenHeader = "X-Workbench-Token";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, string> Assets = new(StringComparer.Ordinal)
    {
        ["/app.js"] = "text/javascript",
        ["/yaml.js"] = "text/javascript",
        ["/triage.js"] = "text/javascript",
        ["/member.js"] = "text/javascript",
        ["/overview.js"] = "text/javascript",
        ["/changes.js"] = "text/javascript",
        ["/reload.js"] = "text/javascript",
        ["/extract.js"] = "text/javascript",
        ["/app.css"] = "text/css",
        ["/wayfinder-expression-editor.js"] = "text/javascript",
        ["/wayfinder-yaml-editor.js"] = "text/javascript",
    };

    public static void MapWorkbench(this WebApplication app, WorkbenchSession session, string token)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use(async (context, next) =>
        {
            // data: images only: the YAML editor draws its error and warning marks as inline SVG.
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "no-store";
            if (context.Request.Host.Host is not ("127.0.0.1" or "localhost"))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal) && !Matches(context.Request.Headers[TokenHeader], token))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            await next(context);
        });

        app.MapGet("/", (HttpContext context) => Matches(context.Request.Query["token"], token) ? Asset("index.html", "text/html") : Results.NotFound());
        foreach (var (path, type) in Assets)
        {
            app.MapGet(path, () => Asset(path.TrimStart('/'), type));
        }

        MapApi(app, session);
    }

    /// <summary>The API the page calls: reading the onboarding, running it, and every change a person can make.</summary>
    private static void MapApi(WebApplication app, WorkbenchSession session)
    {
        app.MapGet("/api/state", () => Results.Json(session.View(), Json));
        app.MapPost("/api/run", () => Results.Json(session.View(), Json));
        app.MapPost("/api/approve", () => Answer(session.Approve()));
        app.MapGet("/api/files", () => Results.Json(session.Files(), Json));
        app.MapGet("/api/extract", () => session.Extract() is var (extract, problems) && extract is not null
            ? Results.Json(extract, Json)
            : Results.Json(new { problems }, Json, statusCode: StatusCodes.Status400BadRequest));
        app.MapGet("/api/fingerprint", () => Results.Json(new { fingerprint = session.Fingerprint() }, Json));
        app.MapPost("/api/overrides", (OverrideRequest request) => Answer(session.AddOverride(request)));
        app.MapGet("/api/members/{key}", (string key) => session.Member(key) is { } member
            ? Results.Json(member, Json)
            : Results.Json(new { problems = new[] { new { code = "MEMBER_NOT_FOUND", message = $"No member has the key '{key}'." } } }, Json, statusCode: StatusCodes.Status404NotFound));
        app.MapPost("/api/members/{key}/example", (string key, NewExample example) => Answer(session.MakeExample(key, example.Name)));
        app.MapPut("/api/files", (FileSave save) => Saved(session.Save(save)));
        app.MapPut("/api/sources/{file}/columns/{column}", (string file, string column, SourceColumnEdit edit) => Answer(session.SetSourceColumn(file, column, edit)));
        app.MapPut("/api/tables/{table}/columns/{column}", (string table, string column, ColumnEdit edit) => Answer(session.SetColumn(new(table, column), edit.Expression)));
        app.MapPost("/api/tables/{table}/columns", (string table, NewColumn column) => Answer(session.AddColumn(new(table, column.Name), column.Expression)));
        app.MapDelete("/api/tables/{table}/columns/{column}", (string table, string column) => Answer(session.RemoveColumn(new(table, column))));
        app.MapPost("/api/tables/{table}/columns/{column}/preview", (string table, string column, ColumnEdit edit) => Answer(session.Preview(new(table, column), edit.Expression)));
    }

    /// <summary>A worked example to make of a member: what it is called.</summary>
    public sealed record NewExample(string Name);

    private static IResult Answer((WorkbenchView? View, IReadOnlyList<Wayfinder.Exchange.Blueprints.BlueprintDiagnostic> Problems) outcome) =>
        outcome.View is null ? Results.Json(new { problems = outcome.Problems }, Json, statusCode: StatusCodes.Status400BadRequest) : Results.Json(outcome.View, Json);

    /// <summary>A save: written (200), refused because the file changed since it was opened (409), or refused as it is (400).</summary>
    private static IResult Saved(FileSaveResult result) => Results.Json(result, Json, statusCode: result.Problems switch
    {
        [] => StatusCodes.Status200OK,
        [{ Code: "FILE_CHANGED" }] => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    });

    private static bool Matches(string? given, string token) =>
        given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(token));

    private static IResult Asset(string name, string type)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"workbench/{name}")
            ?? throw new InvalidOperationException($"The workbench asset '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return Results.Content(reader.ReadToEnd(), type);
    }
}

using Microsoft.AspNetCore.Mvc;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Engine.Http;
using Wayfinder.Engine.Worklist;
using Wayfinder.Exchange.Mcp;
using Wayfinder.Exchange.Targets;

namespace Wayfinder.Exchange.ReferenceApp;

/// <summary>The pipeline and routes: security headers, the home and target pages, a start link, and Wayfinder's worklist and bulk review.</summary>
internal static class ReferenceEndpoints
{
    // The script hash is GOV.UK Frontend's inline js-enabled snippet in PageShell.
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'sha256-GUQ5ad8JK5KmEWmROf3LZd9ge94daqNvd8xy9YS1iDw='; " +
        "style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'self'; form-action 'self'; " +
        "frame-ancestors 'none'; base-uri 'self'; object-src 'none'";

    public static void UseReferenceApp(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            await next();
        });
        app.UseStaticFiles();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
    }

    public static void MapReferenceApp(this WebApplication app)
    {
        const string queue = "/data-team/queue";
        app.MapGet("/", () => Results.Content(Pages.Home(), "text/html"));
        app.MapGet("/target", ([FromServices] InMemoryExchangeTarget target) => Results.Content(Pages.Target(target.Records), "text/html"))
            .RequireAuthorization(ReferenceServices.DataTeamPolicy);
        app.MapGet("/data-team/contributions/new", ([FromServices] IProcessManager engine) =>
        {
            var started = engine.GetCurrentOrStartFresh(ReferenceServices.Blueprint, ReferenceUser.Tenant, ReferenceUser.Id, ReferenceUser.Profile());
            return Results.Redirect($"{queue}/{ReferenceServices.Blueprint}/{started.InstanceId}");
        }).RequireAuthorization(ReferenceServices.DataTeamPolicy);
        app.MapWorklist(prefix: queue, authorizationPolicy: ReferenceServices.DataTeamPolicy).ValidateWayfinderAntiforgery();
        app.MapBulkDatasetReview(prefix: queue, authorizationPolicy: ReferenceServices.DataTeamPolicy).ValidateWayfinderAntiforgery();
        app.MapExchangeMcp(authorizationPolicy: ReferenceServices.DataTeamPolicy);
    }
}

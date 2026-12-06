using Microsoft.AspNetCore.Authentication;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Engine.Services;
using Wayfinder.Engine.Stores;
using Wayfinder.Engine.Worklist;
using Wayfinder.Exchange.Mcp;
using Wayfinder.Exchange.SupportSystem;
using Wayfinder.Exchange.Targets;
using Wayfinder.Models.ServiceDesign;
using Wayfinder.Rendering.GovUk;
using Wayfinder.Services.Sanitization;

namespace Wayfinder.Exchange.ReferenceApp;

/// <summary>What the host registers: a signed-in data officer, in-memory stores, Exchange as a support system, and the engine.</summary>
internal static class ReferenceServices
{
    public const string Blueprint = "contributions-batch";
    public const string DataTeamPolicy = "DataTeam";

    public static void AddReferenceApp(this IServiceCollection services, string blueprints)
    {
        services.AddAuthentication(ReferenceUser.SchemeName).AddScheme<AuthenticationSchemeOptions, ReferenceUser>(ReferenceUser.SchemeName, null);
        services.AddAuthorization(options => options.AddPolicy(DataTeamPolicy, policy => policy.RequireRole(ReferenceUser.Role)));
        services.AddAntiforgery();
        services.AddStores(blueprints);
        services.AddEngine(blueprints);
        services.AddAuthoring();
    }

    private static void AddStores(this IServiceCollection services, string blueprints)
    {
        // Everything is in memory: nothing is kept when the app stops.
        services.AddSingleton<IServiceRequestFileStorage, InMemoryServiceRequestFileStorage>();
        services.AddSingleton<IBulkDatasetStore>(sp => new InMemoryBulkDatasetStore(sp.GetRequiredService<IServiceRequestFileStorage>()));
        services.AddSingleton<InMemoryExchangeTarget>();
        services.AddSingleton<IExchangeTarget>(sp => sp.GetRequiredService<InMemoryExchangeTarget>());
        services.AddExchangeSupportSystem([File.ReadAllText(Path.Combine(blueprints, "contributions.yaml"))]);
    }

    /// <summary>MCP authoring tools for agents, with the contributions table as the target schema. Values stay masked.</summary>
    private static void AddAuthoring(this IServiceCollection services)
    {
        services.AddExchangeMcp();
        services.AddSingleton<ITargetSchemaProvider>(new FixedTargetSchema(
        [
            new TargetTable("contributions",
            [
                new TargetColumn("memberRef", "text", true, "The member's reference, M and six digits."),
                new TargetColumn("nino", "text", true, "National Insurance number."),
                new TargetColumn("payDate", "date", true),
                new TargetColumn("pensionablePay", "decimal", true),
                new TargetColumn("employeeContribution", "decimal", true),
                new TargetColumn("employerContribution", "decimal", true),
                new TargetColumn("basis", "text", false, "Percentage or Fixed."),
            ], "One row per member per pay date."),
        ]));
    }

    private static void AddEngine(this IServiceCollection services, string blueprints)
    {
        services.AddSingleton<IServiceBlueprintStore>(
            new SingleDefinitionServiceBlueprintStore(ServiceBlueprintYaml.Deserialize(File.ReadAllText(Path.Combine(blueprints, "contributions-batch.yaml")))));
        services.AddSingleton(sp => new ProcessManagerEngine(
            sp.GetRequiredService<ILogger<ProcessManagerEngine>>(),
            sp.GetRequiredService<IServiceBlueprintStore>(),
            new PassthroughContentSanitizer(),
            supportSystemClients: sp.GetServices<ISupportSystemClient>(),
            bulkDatasetStore: sp.GetRequiredService<IBulkDatasetStore>()));
        services.AddSingleton<IProcessManager>(sp => sp.GetRequiredService<ProcessManagerEngine>());
        services.AddSingleton(new GovUkComponentRenderer());
        services.AddWorklist(options =>
        {
            options.ResolveTenantId = _ => ReferenceUser.Tenant;
            options.ResolveAccessProfile = _ => ReferenceUser.Profile();
            options.RenderPage = (title, body, _) => PageShell.Render(title, body);
            options.WorklistPageTitle = "Data team queue";
            options.ReviewPageTitle = "Contributions file";
        });
    }
}

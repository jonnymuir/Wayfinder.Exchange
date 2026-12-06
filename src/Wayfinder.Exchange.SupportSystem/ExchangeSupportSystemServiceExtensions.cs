using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Exchange.Targets;
using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.SupportSystem;

public static class ExchangeSupportSystemServiceExtensions
{
    /// <summary>
    /// Publishes mapping blueprints as Wayfinder Exchange support system capabilities and registers the
    /// client. Call it during startup, before the engine reads any service blueprint, because Wayfinder's
    /// support system registry freezes on first read. The host must register an
    /// <see cref="IServiceRequestFileStorage"/>; an <see cref="IBulkDatasetStore"/> enables replays with
    /// people's corrections, and an <see cref="IExchangeTarget"/> defaults to an in-memory one.
    /// </summary>
    public static IServiceCollection AddExchangeSupportSystem(this IServiceCollection services, IEnumerable<string> blueprintYaml)
    {
        ArgumentNullException.ThrowIfNull(services);
        var catalog = new ExchangeBlueprintCatalog(blueprintYaml);
        ExchangeSupportSystem.Register(catalog.Blueprints);
        services.AddSingleton(catalog);
        services.TryAddSingleton<IExchangeTarget, InMemoryExchangeTarget>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new ExchangeSupportSystemClient(
            catalog,
            new ExchangeHost(
                provider.GetRequiredService<IServiceRequestFileStorage>(),
                provider.GetRequiredService<IExchangeTarget>(),
                provider.GetService<IBulkDatasetStore>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<CalculationFunctionRegistry>())));
        services.AddSingleton<ISupportSystemClient>(provider => provider.GetRequiredService<ExchangeSupportSystemClient>());
        return services;
    }
}

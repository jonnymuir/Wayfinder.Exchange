using Wayfinder.Exchange.SupportSystem;

namespace Wayfinder.Exchange.Tests.SupportSystem;

/// <summary>
/// Wayfinder's support system registry is static and freezes on first read, so the tests publish the
/// example mapping blueprints once per test run and share the catalog.
/// </summary>
internal static class ExchangeRegistration
{
    private static readonly Lazy<ExchangeBlueprintCatalog> Lazy = new(() =>
    {
        var catalog = new ExchangeBlueprintCatalog([File.ReadAllText(Path.Combine("examples", "contributions", "contributions.yaml"))]);
        ExchangeSupportSystem.Register(catalog.Blueprints);
        return catalog;
    });

    public static ExchangeBlueprintCatalog Catalog => Lazy.Value;

    public static void EnsureRegistered() => _ = Lazy.Value;
}

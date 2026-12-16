using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;
using Tevrin.Packs.Forecasting;
using Tevrin.Packs.Markets;
using Tevrin.Packs.Studio;

namespace Tevrin.Packs;

/// <summary>
/// FR-433 (1.0.0), FR-579 (1.1.0): the official packs in a host. Every pack folder of this assembly (<c>Packs/&lt;pack
/// id&gt;/</c>, found by <see cref="PackFolders"/>) is registered, so a new pack is a new folder: the Impulse coaching pack
/// (FR-338–FR-341), the job applications pack (FR-378–FR-390), the content studio pack (FR-398–FR-405), the forecasting
/// desk (FR-407–FR-416) and the market research desk (FR-418–FR-429). A folder with compiled guards, handlers or inputs
/// sources binds them through its <see cref="IPackServices"/>. The packs' agent stages run on the generic agent stage job
/// with the generic hooks (budget, token accounting, audit and redaction, D-0.8.0-7). The desks' market data adapters
/// (FR-408's Polymarket, FR-419's Alpaca) live in Tevrin.Infrastructure, so the host binds them
/// (<c>AddPolymarketMarketData()</c>, <c>AddAlpacaMarketData()</c>). The SDLC pack is the host's own.
/// </summary>
public static class OfficialPacks
{
    /// <summary>
    /// The order the registry lists the official packs' pipelines in, as 1.0.0 registered them (it only orders: a folder
    /// not named here is still registered, after these, by id).
    /// </summary>
    public static IReadOnlyList<string> RegistrationSequence { get; } =
        [CoachPack.PackId, CareersPack.PackId, StudioPack.PackId, ForecastingPack.PackId, MarketsPack.PackId];

    /// <summary>One pack per folder of this assembly, in <see cref="RegistrationSequence"/>.</summary>
    public static IReadOnlyList<EmbeddedPack> Discover() => PackFolders.Discover(typeof(OfficialPacks).Assembly, RegistrationSequence);

    public static IServiceCollection AddOfficialPacks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var bindings = PackServices();
        var packs = Discover();
        var unbound = bindings.Keys.Where(id => packs.All(p => p.Id != id)).ToList();
        if (unbound.Count > 0)
        {
            throw new InvalidOperationException($"No pack folder for the pack services of: {string.Join(", ", unbound)}.");
        }

        foreach (var pack in packs)
        {
            services.AddPipelinePack(pack);
            if (bindings.TryGetValue(pack.Id, out var binding))
            {
                binding.AddServices(services);
            }
        }

        return services.AddOfficialSecretFallbacks();
    }

    /// <summary>This assembly's <see cref="IPackServices"/>, by pack id (one at most per pack).</summary>
    private static Dictionary<string, IPackServices> PackServices() =>
        typeof(OfficialPacks).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IPackServices).IsAssignableFrom(t))
            .Select(t => (IPackServices)Activator.CreateInstance(t)!)
            .GroupBy(b => b.PackId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Count() == 1
                    ? g.Single()
                    : throw new InvalidOperationException($"More than one pack services class for pack '{g.Key}'."),
                StringComparer.Ordinal);

    /// <summary>
    /// FR-517 (1.0.0): the desks' data source secrets bind to the market data settings they already read, so no deployed
    /// variable changes: <c>Packs:Official:&lt;packId&gt;:Secrets:&lt;NAME&gt;</c> wins when set, then these, then their
    /// defaults (the adapters' own).
    /// </summary>
    private const string PaperApi = "https://paper-api.alpaca.markets";

    private static IServiceCollection AddOfficialSecretFallbacks(this IServiceCollection services)
    {
        services.AddSingleton(new OfficialSecretFallback(ForecastingPack.PackId, "BASE_URL", "MarketData:Polymarket:BaseUrl", "https://gamma-api.polymarket.com"));
        services.AddSingleton(new OfficialSecretFallback(MarketsPack.PackId, "ALPACA_KEY_ID", "MarketData:Alpaca:KeyId"));
        services.AddSingleton(new OfficialSecretFallback(MarketsPack.PackId, "ALPACA_SECRET_KEY", "MarketData:Alpaca:SecretKey"));
        services.AddSingleton(new OfficialSecretFallback(MarketsPack.PackId, "DATA_BASE_URL", "MarketData:Alpaca:DataBaseUrl", "https://data.alpaca.markets"));
        services.AddSingleton(new OfficialSecretFallback(MarketsPack.PackId, "ASSET_BASE_URL", "MarketData:Alpaca:AssetBaseUrl", PaperApi)
        {
            // AlpacaOptions' check: the asset lookup goes to the paper API only, never the live trading API.
            Accepts = url => string.Equals(url.TrimEnd('/'), PaperApi, StringComparison.OrdinalIgnoreCase),
        });
        return services;
    }
}

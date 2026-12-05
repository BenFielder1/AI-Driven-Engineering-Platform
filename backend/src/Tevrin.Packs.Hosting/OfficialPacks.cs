using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Pack.Forecasting;
using Tevrin.Pack.Markets;

namespace Tevrin.Packs.Hosting;

/// <summary>
/// FR-433 (1.0.0): the official packs in a host. Registers, in this order, the Impulse coaching pack (FR-338–FR-341), the
/// job applications pack (FR-378–FR-390), the content studio pack (FR-398–FR-405), the forecasting desk (FR-407–FR-416)
/// and the market research desk (FR-418–FR-429), each with its guards, handlers and inputs sources. The packs' agent
/// stages run on the generic agent stage job with the generic hooks (budget, token accounting, audit and redaction,
/// D-0.8.0-7). The desks' market data adapters (FR-408's Polymarket, FR-419's Alpaca) live in Tevrin.Infrastructure, so
/// the host binds them (<c>AddPolymarketMarketData()</c>, <c>AddAlpacaMarketData()</c>). The SDLC pack is the host's own.
/// </summary>
public static class OfficialPacks
{
    public static IServiceCollection AddOfficialPacks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .AddCoachPipeline()
            .AddCareersPipelines()
            .AddStudioPipelines()
            .AddForecastingPipelines()
            .AddMarketsPipelines()
            .AddOfficialSecretFallbacks();
    }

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

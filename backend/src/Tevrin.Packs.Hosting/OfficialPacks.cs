using Microsoft.Extensions.DependencyInjection;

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
            .AddMarketsPipelines();
    }
}

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Infrastructure.MarketData.Polymarket;

/// <summary>FR-408: the host's registration of the Polymarket adapter as the forecasting desk's market source.</summary>
public static class PolymarketServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="PolymarketOptions"/> (<c>MarketData:Polymarket</c>), and registers
    /// <see cref="PolymarketMarketSource"/> as <see cref="IPredictionMarketSource"/> on a named client that follows no
    /// redirects, uses no proxy credentials or cookies, and leaves timeouts to the adapter's per-attempt limit.
    /// </summary>
    public static IServiceCollection AddPolymarketMarketData(this IServiceCollection services)
    {
        services.AddOptions<PolymarketOptions>().BindConfiguration(PolymarketOptions.SectionName);
        services.AddSingleton(PolymarketLimits.Default);
        services.AddHttpClient<IPredictionMarketSource, PolymarketMarketSource>(PolymarketMarketSource.HttpClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("tevrin-platform");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            });
        return services;
    }
}

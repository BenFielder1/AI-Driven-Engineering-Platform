using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Infrastructure.MarketData.Alpaca;

/// <summary>FR-419, FR-429: the host's registration of the Alpaca adapter as the markets desk's price source.</summary>
public static class AlpacaServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="AlpacaOptions"/> (<c>MarketData:Alpaca</c>), validated at start-up (keys optional), and registers
    /// <see cref="AlpacaPriceHistorySource"/> as <see cref="IPriceHistorySource"/> on a named client that follows no
    /// redirects, uses no cookies, leaves timeouts to the adapter's per-attempt limit, and redacts the key headers from any
    /// HTTP client log.
    /// </summary>
    public static IServiceCollection AddAlpacaMarketData(this IServiceCollection services)
    {
        services.AddOptions<AlpacaOptions>().BindConfiguration(AlpacaOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AlpacaOptions>, AlpacaOptionsValidator>();
        services.AddSingleton(AlpacaLimits.Default);
        services.AddHttpClient<IPriceHistorySource, AlpacaPriceHistorySource>(AlpacaPriceHistorySource.HttpClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("tevrin-platform");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            })
            .RedactLoggedHeaders([AlpacaPriceHistorySource.KeyIdHeader, AlpacaPriceHistorySource.SecretKeyHeader]);
        return services;
    }
}

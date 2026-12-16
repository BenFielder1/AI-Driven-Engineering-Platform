using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Infrastructure.MarketData.Alpaca;

/// <summary>
/// FR-419: the markets desk's <see cref="IPriceHistorySource"/> over Alpaca's market data API (daily bars, the configured
/// feed, split-adjusted) and the paper API's asset lookup. It sends only <c>GET</c> requests, to the configured data and
/// asset base URLs, with the key id and secret as request headers. Each attempt has a 10 s timeout; a 5xx answer or a
/// timeout is retried twice; a response over 2 MB is refused; redirects aren't followed. Without keys it fails with
/// <c>MARKET_DATA_UNAVAILABLE</c> and makes no request. Unknown symbols are <c>MARKET_DATA_NOT_FOUND</c>; every other
/// failure is <c>MARKET_DATA_UNAVAILABLE</c>. There is no code that places, changes or reads orders, positions or the
/// account (FR-425, D-0.9.0-18). The keys are never logged or put in a message.
/// </summary>
public sealed partial class AlpacaPriceHistorySource(
    HttpClient http, IOptions<AlpacaOptions> options, AlpacaLimits limits, ILogger<AlpacaPriceHistorySource> logger) : IPriceHistorySource
{
    /// <summary>The named client the host registers (no redirects, no default timeout: each attempt has its own).</summary>
    public const string HttpClientName = "alpaca";

    /// <summary>FR-419: the message of a stage that runs without keys.</summary>
    public const string NotConfigured = "Alpaca market data isn't configured: set MarketData:Alpaca:KeyId and MarketData:Alpaca:SecretKey.";

    public const string KeyIdHeader = "APCA-API-KEY-ID";

    public const string SecretKeyHeader = "APCA-API-SECRET-KEY";

    /// <summary>The most bars one request asks for (one page covers 380 calendar days).</summary>
    public const int PageLimit = 10000;

    [GeneratedRegex("^[A-Z][A-Z.]{0,9}$", RegexOptions.CultureInvariant)]
    private static partial Regex SymbolPattern();

    public async Task<IReadOnlyList<DailyBar>> GetDailyBarsAsync(string symbol, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var (settings, checkedSymbol) = Ready(symbol);
        var feed = settings.EffectiveFeed;
        var query = string.Join('&',
            "timeframe=1Day",
            "start=" + Uri.EscapeDataString(Timestamp(since)),
            "end=" + Uri.EscapeDataString(Timestamp(until)),
            "limit=" + PageLimit.ToString(CultureInfo.InvariantCulture),
            "adjustment=split",
            "feed=" + Uri.EscapeDataString(feed),
            "sort=asc");
        var uri = new Uri(Base(settings.DataBaseUrl, "DataBaseUrl"), $"v2/stocks/{Uri.EscapeDataString(checkedSymbol)}/bars?{query}");
        using var document = await GetAsync(uri, settings, notFoundOn422: true, cancellationToken).ConfigureAwait(false)
            ?? throw new PriceHistoryException(MarketDataErrorCodes.NotFound, $"Alpaca has no bars for '{checkedSymbol}'.");
        return Read(() => AlpacaJson.Bars(document.RootElement));
    }

    public async Task<MarketAsset> GetAssetAsync(string symbol, CancellationToken cancellationToken)
    {
        var (settings, checkedSymbol) = Ready(symbol);
        var uri = new Uri(Base(settings.AssetBaseUrl, "AssetBaseUrl"), "v2/assets/" + Uri.EscapeDataString(checkedSymbol));
        using var document = await GetAsync(uri, settings, notFoundOn422: false, cancellationToken).ConfigureAwait(false)
            ?? throw new PriceHistoryException(MarketDataErrorCodes.NotFound, $"Alpaca has no asset '{checkedSymbol}'.");
        return Read(() => AlpacaJson.Asset(document.RootElement));
    }

    /// <summary>The settings and the upper-cased symbol, or why no request is made (no keys, a malformed symbol).</summary>
    private (AlpacaOptions Settings, string Symbol) Ready(string symbol)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new PriceHistoryException(MarketDataErrorCodes.Unavailable, NotConfigured);
        }

        var upper = (symbol ?? string.Empty).Trim().ToUpperInvariant();
        return SymbolPattern().IsMatch(upper)
            ? (settings, upper)
            : throw new PriceHistoryException(MarketDataErrorCodes.NotFound, $"'{Clip(symbol)}' isn't a US stock or ETF symbol.");
    }

    /// <summary>One read: the parsed body, or <c>null</c> on 404 (or 422, an invalid symbol, for bars). Retries a 5xx
    /// answer or a timeout <see cref="AlpacaLimits.Retries"/> times.</summary>
    private async Task<JsonDocument?> GetAsync(Uri uri, AlpacaOptions settings, bool notFoundOn422, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var last = attempt > limits.Retries;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(limits.AttemptTimeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.TryAddWithoutValidation(KeyIdHeader, settings.KeyId!.Trim());
                request.Headers.TryAddWithoutValidation(SecretKeyHeader, settings.SecretKey!.Trim());
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                LogAnswer(logger, uri.AbsolutePath, status, attempt);
                if (response.StatusCode == HttpStatusCode.NotFound || (notFoundOn422 && status == 422))
                {
                    return null;
                }

                if (status >= 500 && !last)
                {
                    await Task.Delay(limits.RetryDelay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw Unavailable($"Alpaca refused the market data keys ({status.ToString(CultureInfo.InvariantCulture)}).");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw Unavailable($"Alpaca answered {status.ToString(CultureInfo.InvariantCulture)} for {uri.AbsolutePath}"
                        + (status >= 500 ? $" after {Attempts(attempt)}." : "."));
                }

                return await ReadAsync(response, uri, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                LogTimeout(logger, uri.AbsolutePath, attempt);
                if (last)
                {
                    throw Unavailable($"Alpaca didn't answer {uri.AbsolutePath} within {Seconds(limits.AttemptTimeout)} s, after {Attempts(attempt)}.");
                }

                await Task.Delay(limits.RetryDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException e)
            {
                throw Unavailable($"Alpaca couldn't be reached: {e.Message}", e);
            }
        }
    }

    /// <summary>The body, parsed, refusing more than <see cref="AlpacaLimits.MaxResponseBytes"/>.</summary>
    private async Task<JsonDocument> ReadAsync(HttpResponseMessage response, Uri uri, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } length && length > limits.MaxResponseBytes)
        {
            throw TooLarge(uri);
        }

        using var body = new MemoryStream();
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (body.Length + read > limits.MaxResponseBytes)
                {
                    throw TooLarge(uri);
                }

                body.Write(buffer, 0, read);
            }
        }

        try
        {
            return JsonDocument.Parse(body.ToArray());
        }
        catch (JsonException e)
        {
            throw Unavailable($"Alpaca's answer for {uri.AbsolutePath} isn't JSON.", e);
        }
    }

    private static T Read<T>(Func<T> map)
    {
        try
        {
            return map();
        }
        catch (FormatException e)
        {
            throw Unavailable($"Alpaca's answer couldn't be read: {e.Message}", e);
        }
    }

    private static Uri Base(string configured, string setting) =>
        AlpacaOptions.BaseUri(configured) ?? throw Unavailable($"{AlpacaOptions.SectionName}:{setting} isn't an absolute http(s) URL.");

    private PriceHistoryException TooLarge(Uri uri) =>
        Unavailable($"Alpaca's answer for {uri.AbsolutePath} is over {(limits.MaxResponseBytes / 1024).ToString(CultureInfo.InvariantCulture)} KB.");

    private static PriceHistoryException Unavailable(string message, Exception? inner = null) => new(MarketDataErrorCodes.Unavailable, message, inner);

    private static string Timestamp(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Attempts(int attempts) => attempts == 1 ? "1 attempt" : $"{attempts.ToString(CultureInfo.InvariantCulture)} attempts";

    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Clip(string? text) => text is { Length: > 40 } ? text[..40] + "…" : text ?? string.Empty;

    [LoggerMessage(Level = LogLevel.Information, Message = "Alpaca GET {Path} answered {StatusCode} (attempt {Attempt})")]
    private static partial void LogAnswer(ILogger logger, string path, int statusCode, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alpaca GET {Path} timed out (attempt {Attempt})")]
    private static partial void LogTimeout(ILogger logger, string path, int attempt);
}

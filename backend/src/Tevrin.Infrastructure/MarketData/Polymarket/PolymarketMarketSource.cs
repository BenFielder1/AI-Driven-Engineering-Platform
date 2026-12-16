using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Infrastructure.MarketData.Polymarket;

/// <summary>
/// FR-408: the forecasting desk's <see cref="IPredictionMarketSource"/> over Polymarket's public, read-only market data
/// API (Gamma), which needs no key. It sends only <c>GET</c> requests to the configured base URL
/// (<c>MarketData:Polymarket:BaseUrl</c>): <c>markets/slug/&lt;m&gt;</c> for a market and <c>events/slug/&lt;e&gt;</c> for
/// an event. Each attempt has a 10 s timeout; a 5xx answer or a timeout is retried twice; a response over 2 MB is
/// refused; redirects aren't followed (the client's handler has them off), so nothing leaves the configured host.
/// Unknown markets are <c>MARKET_DATA_NOT_FOUND</c>; every other failure is <c>MARKET_DATA_UNAVAILABLE</c>. There is no
/// code that trades, holds funds or authenticates (D-0.9.0-18).
/// </summary>
public sealed partial class PolymarketMarketSource(
    HttpClient http, IOptions<PolymarketOptions> options, PolymarketLimits limits, ILogger<PolymarketMarketSource> logger) : IPredictionMarketSource
{
    /// <summary>The named client the host registers (no redirects, no default timeout: each attempt has its own).</summary>
    public const string HttpClientName = "polymarket";

    public async Task<PredictionMarket> GetMarketAsync(string market, CancellationToken cancellationToken)
    {
        var reference = PolymarketReference.Parse(market)
            ?? throw new PredictionMarketException(
                MarketDataErrorCodes.NotFound, $"'{Clip(market)}' isn't a Polymarket market slug or a polymarket.com market or event URL.");
        var baseUri = BaseUri();
        try
        {
            switch (reference.Kind)
            {
                case PolymarketReferenceKind.Market:
                    return await MarketAsync(baseUri, reference.Slug, reference.EventSlug, cancellationToken).ConfigureAwait(false)
                        ?? throw NotFound($"Polymarket has no market '{reference.Slug}'.");

                case PolymarketReferenceKind.Event:
                    return await EventAsync(baseUri, reference.Slug, cancellationToken).ConfigureAwait(false)
                        ?? throw NotFound($"Polymarket has no event '{reference.Slug}' with a market.");

                default:
                    // A bare slug is a market's; when no market has it, an event's (one more request, only then).
                    return await MarketAsync(baseUri, reference.Slug, null, cancellationToken).ConfigureAwait(false)
                        ?? await EventAsync(baseUri, reference.Slug, cancellationToken).ConfigureAwait(false)
                        ?? throw NotFound($"Polymarket has no market or event '{reference.Slug}'.");
            }
        }
        catch (FormatException e)
        {
            throw new PredictionMarketException(MarketDataErrorCodes.Unavailable, $"Polymarket's answer couldn't be read: {e.Message}", e);
        }
    }

    private async Task<PredictionMarket?> MarketAsync(Uri baseUri, string slug, string? eventSlug, CancellationToken cancellationToken)
    {
        using var document = await GetAsync(new Uri(baseUri, "markets/slug/" + Uri.EscapeDataString(slug)), cancellationToken).ConfigureAwait(false);
        return document is null ? null : PolymarketJson.Market(document.RootElement, eventSlug);
    }

    private async Task<PredictionMarket?> EventAsync(Uri baseUri, string slug, CancellationToken cancellationToken)
    {
        using var document = await GetAsync(new Uri(baseUri, "events/slug/" + Uri.EscapeDataString(slug)), cancellationToken).ConfigureAwait(false);
        return document is null ? null : PolymarketJson.Event(document.RootElement);
    }

    /// <summary>One read: the parsed body, or <c>null</c> on 404. Retries a 5xx answer or a timeout
    /// <see cref="PolymarketLimits.Retries"/> times.</summary>
    private async Task<JsonDocument?> GetAsync(Uri uri, CancellationToken cancellationToken)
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
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                LogAnswer(logger, uri.AbsolutePath, status, attempt);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (status >= 500 && !last)
                {
                    await Task.Delay(limits.RetryDelay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw Unavailable($"Polymarket answered {status.ToString(CultureInfo.InvariantCulture)} for {uri.AbsolutePath}"
                        + (status >= 500 ? $" after {Attempts(attempt)}." : "."));
                }

                return await ReadAsync(response, uri, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                LogTimeout(logger, uri.AbsolutePath, attempt);
                if (last)
                {
                    throw Unavailable($"Polymarket didn't answer {uri.AbsolutePath} within {Seconds(limits.AttemptTimeout)} s, after {Attempts(attempt)}.");
                }

                await Task.Delay(limits.RetryDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException e)
            {
                throw Unavailable($"Polymarket couldn't be reached: {e.Message}", e);
            }
        }
    }

    /// <summary>The body, parsed, refusing more than <see cref="PolymarketLimits.MaxResponseBytes"/>.</summary>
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
            throw Unavailable($"Polymarket's answer for {uri.AbsolutePath} isn't JSON.", e);
        }
    }

    private Uri BaseUri()
    {
        var configured = options.Value.BaseUrl?.Trim();
        if (string.IsNullOrEmpty(configured)
            || !Uri.TryCreate(configured.EndsWith('/') ? configured : configured + "/", UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            throw Unavailable($"{PolymarketOptions.SectionName}:BaseUrl isn't an absolute http(s) URL.");
        }

        return uri;
    }

    private PredictionMarketException TooLarge(Uri uri) =>
        Unavailable($"Polymarket's answer for {uri.AbsolutePath} is over {(limits.MaxResponseBytes / 1024).ToString(CultureInfo.InvariantCulture)} KB.");

    private static PredictionMarketException Unavailable(string message, Exception? inner = null) =>
        new(MarketDataErrorCodes.Unavailable, message, inner);

    private static PredictionMarketException NotFound(string message) => new(MarketDataErrorCodes.NotFound, message);

    private static string Attempts(int attempts) => attempts == 1 ? "1 attempt" : $"{attempts.ToString(CultureInfo.InvariantCulture)} attempts";

    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Clip(string? text) => text is { Length: > 200 } ? text[..200] + "…" : text ?? string.Empty;

    [LoggerMessage(Level = LogLevel.Information, Message = "Polymarket GET {Path} answered {StatusCode} (attempt {Attempt})")]
    private static partial void LogAnswer(ILogger logger, string path, int statusCode, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polymarket GET {Path} timed out (attempt {Attempt})")]
    private static partial void LogTimeout(ILogger logger, string path, int attempt);
}

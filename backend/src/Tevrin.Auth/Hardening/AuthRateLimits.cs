using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Tevrin.Auth.Configuration;
using Tevrin.Auth.Server;

namespace Tevrin.Auth.Hardening;

/// <summary>
/// FR-477: fixed-window limits before authentication: on <c>/connect/token</c> per client IP and per (claimed client
/// id, IP), 30 a minute each; on <c>/connect/register</c> per IP and per initial access token, 10 an hour each. FR-531:
/// token requests naming the web client (code exchanges, all from <c>api</c>) have their own per-IP bucket instead. Both
/// apply (chained); other paths are unlimited. The per-client token limit counts only authenticated requests
/// (<see cref="ClientRateLimitHandler"/>), so a caller who only knows a client id can't spend that client's budget.
/// Behind the platform edge the IP comes from <c>X-Forwarded-For</c> (Tevrin.Hosting). A refused request gets 429 with
/// <c>Retry-After</c> and an OAuth-style body (<see cref="WriteTooManyRequestsAsync"/>).
/// </summary>
public static partial class AuthRateLimits
{
    public const string TokenPath = "/" + AuthServerSetup.TokenEndpointPath;
    public const string RegisterPath = "/" + AuthServerSetup.RegistrationEndpointPath;

    /// <summary>The <c>error</c> of a 429 answer.</summary>
    public const string RateLimitedError = "rate_limited";

    private const string ClientIdItem = "tevrin.auth.client";
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    public static IServiceCollection AddAuthRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(ByAddress),
                PartitionedRateLimiter.Create<HttpContext, string>(ByClient));
            options.OnRejected = WriteRejectionAsync;
        });

    /// <summary>Reads the claimed client id of a token request (its form is buffered for OpenIddict), before the
    /// limiter. Register before <c>UseRateLimiter</c>.</summary>
    public static IApplicationBuilder UseClientIdentification(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (IsPath(context, TokenPath))
            {
                string? formClientId = null;
                if (context.Request.HasFormContentType)
                {
                    try
                    {
                        formClientId = (await context.Request.ReadFormAsync(context.RequestAborted))["client_id"];
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or BadHttpRequestException)
                    {
                        // A malformed body: OpenIddict answers it; only the IP limit applies.
                    }
                }

                context.Items[ClientIdItem] = ClientIdentity.FromRequest(context.Request.Headers.Authorization, formClientId);
            }
            else if (IsPath(context, RegisterPath))
            {
                context.Items[ClientIdItem] = TokenFingerprint(context.Request.Headers.Authorization);
            }

            await next(context);
        });

    private static RateLimitPartition<string> ByAddress(HttpContext context)
    {
        var settings = Settings(context);
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (IsPath(context, TokenPath))
        {
            // FR-531: the web client's code exchanges all come from api's address; they get their own bucket.
            return IsWebClient(context)
                ? FixedWindow($"token-web-ip:{address}", settings.WebTokenPerIpPerMinute, Minute)
                : FixedWindow($"token-ip:{address}", settings.TokenPerIpPerMinute, Minute);
        }

        return IsPath(context, RegisterPath)
            ? FixedWindow($"register-ip:{address}", settings.RegisterPerIpPerHour, Hour)
            : RateLimitPartition.GetNoLimiter(string.Empty);
    }

    private static RateLimitPartition<string> ByClient(HttpContext context)
    {
        if (context.Items[ClientIdItem] is not string client || (IsPath(context, TokenPath) && IsWebClient(context)))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        var settings = Settings(context);
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return IsPath(context, TokenPath)
            ? FixedWindow($"token-client-ip:{client}|{address}", settings.TokenPerClientPerMinute, Minute)
            : FixedWindow($"register-token:{client}", settings.RegisterPerTokenPerHour, Hour);
    }

    private static RateLimitPartition<string> FixedWindow(string key, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => WindowOptions(permits, window));

    /// <summary>A fixed window of <paramref name="permits"/> requests per <paramref name="window"/>, with no queue.</summary>
    public static FixedWindowRateLimiterOptions WindowOptions(int permits, TimeSpan window) => new()
    {
        PermitLimit = permits,
        Window = window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    private static AuthRateLimitSettings Settings(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<AuthServerOptions>>().Value.RateLimits;

    /// <summary>Whether a token request claims to be the web client (FR-531); its secret is checked by OpenIddict.</summary>
    private static bool IsWebClient(HttpContext context) =>
        context.Items[ClientIdItem] is string client
        && string.Equals(client, context.RequestServices.GetRequiredService<IOptions<AuthServerOptions>>().Value.WebClient.ClientId, StringComparison.Ordinal);

    private static bool IsPath(HttpContext context, string path) =>
        context.Request.Path.Equals(path, StringComparison.OrdinalIgnoreCase);

    /// <summary>A bearer token's SHA-256 prefix (the token itself is never kept), or <see langword="null"/>.</summary>
    private static string? TokenFingerprint(string? authorization)
    {
        const string bearer = "Bearer ";
        if (authorization is null || !authorization.StartsWith(bearer, StringComparison.OrdinalIgnoreCase) || authorization.Length == bearer.Length)
        {
            return null;
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(authorization[bearer.Length..].Trim())))[..16];
    }

    private static ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken) =>
        WriteTooManyRequestsAsync(context.HttpContext, context.Lease, cancellationToken);

    /// <summary>The 429 answer: <c>Retry-After</c> from the lease, <c>no-store</c> (<see cref="NoStoreHeaders"/>) and
    /// <c>{"error":"rate_limited"}</c>. Counted as a refused token request on the token endpoint.</summary>
    public static async ValueTask WriteTooManyRequestsAsync(HttpContext http, RateLimitLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(lease);
        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        if (IsPath(http, TokenPath))
        {
            AuthTelemetry.TokenRefused(RateLimitedError);
        }

        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuthRateLimits));
        LogRateLimited(logger, http.Request.Path.ToString());
        await http.Response.WriteAsJsonAsync(
            new Dictionary<string, string> { ["error"] = RateLimitedError, ["error_description"] = "Too many requests. Try again later." },
            cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit exceeded for {Path}")]
    private static partial void LogRateLimited(ILogger logger, string path);
}

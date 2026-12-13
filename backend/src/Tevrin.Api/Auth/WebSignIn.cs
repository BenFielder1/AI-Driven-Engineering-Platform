using System.Reflection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Tevrin.Domain.Common;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Api.Auth;

/// <summary>
/// FR-535 (1.0.0, M109): <c>api</c> as the confidential OpenID Connect client <c>tevrin-web</c> of the auth host (section
/// <c>Auth</c>, the names the auth host and <c>consumer-api</c> use). Read once at start-up; <see cref="WebSignInRules"/>
/// decides whether the API may start with them.
/// </summary>
public sealed class WebSignInOptions
{
    public const string SectionName = "Auth";

    /// <summary><c>Auth:Issuer</c>: the auth host's public URL (<c>https://auth.tevrin.dev/</c>). Required outside Development
    /// and Testing; there it defaults to the dev loop's <see cref="WebSignInRules.DevelopmentIssuer"/>.</summary>
    public string? Issuer { get; set; }

    /// <summary><c>Auth:MetadataAddress</c> (optional, D-1.0.0-63): where the discovery document is fetched from (the
    /// private network). Requests to the issuer's origin (keys, token endpoint) then go to this origin instead.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary><c>Auth:AllowHttpMetadata</c>: outside Development and Testing, fetch the metadata over plain http from
    /// <see cref="MetadataAddress"/> (a private network the platform isolates).</summary>
    public bool AllowHttpMetadata { get; set; }

    /// <summary><c>Auth:AllowLoopbackHttp</c>: outside Development and Testing, accept a plain-http issuer on a loopback host
    /// (the Docker Desktop cluster).</summary>
    public bool AllowLoopbackHttp { get; set; }

    public WebClientOptions WebClient { get; init; } = new();

    public sealed class WebClientOptions
    {
        /// <summary><c>Auth:WebClient:ClientId</c> (default <c>tevrin-web</c>).</summary>
        public string ClientId { get; set; } = WebSignInRules.DefaultClientId;

        /// <summary><c>Auth:WebClient:ClientSecret</c>: the same value as on the auth host. A secret, never logged.
        /// Required outside Development and Testing (D-1.0.0-85).</summary>
        public string? ClientSecret { get; set; }
    }
}

/// <summary>A setting that stops the API: the configuration <paramref name="Key"/> and why. Never holds a value.</summary>
public sealed record WebSignInProblem(string Key, string Message)
{
    public string LogLine => $"The API won't start: {Key} {Message}";
}

/// <summary>What the OpenID Connect client uses, once the settings are accepted.</summary>
public sealed record WebSignInSettings(Uri Issuer, Uri MetadataAddress, string ClientId, string? ClientSecret);

/// <summary>
/// FR-535, FR-536 (pure): the web client's settings and addresses. The issuer is required outside Development and Testing
/// (https, or a loopback http host with <c>Auth:AllowLoopbackHttp</c>); the metadata address needs https there unless
/// <c>Auth:AllowHttpMetadata</c> is on. The client id is required and can't look like a developer app's; the secret is
/// required outside Development and Testing, matching the auth host (D-1.0.0-85).
/// </summary>
public static class WebSignInRules
{
    public const string IssuerKey = "Auth:Issuer";
    public const string MetadataAddressKey = "Auth:MetadataAddress";
    public const string AllowLoopbackHttpKey = "Auth:AllowLoopbackHttp";
    public const string AllowHttpMetadataKey = "Auth:AllowHttpMetadata";
    public const string ClientIdKey = "Auth:WebClient:ClientId";
    public const string ClientSecretKey = "Auth:WebClient:ClientSecret";

    public const string DefaultClientId = "tevrin-web";

    /// <summary>The dev loop's auth host (CLAUDE.md: port 5081), the issuer in Development and Testing when none is set.</summary>
    public const string DevelopmentIssuer = "http://localhost:5081/";

    /// <summary>The OpenID Connect scheme. Never the default challenge: API routes still answer 401 JSON.</summary>
    public const string Scheme = "TevrinOidc";

    /// <summary>FR-535: the callback, under <c>App:PublicBaseUrl</c>.</summary>
    public const string CallbackPath = "/api/auth/oidc/callback";

    /// <summary>FR-535: <c>GET /api/auth/signin</c>.</summary>
    public const string SignInPath = "/api/auth/signin";

    /// <summary>The correlation and nonce cookies' path.</summary>
    public const string CookiePath = "/api/auth";

    /// <summary>FR-535: where any failure of the flow lands.</summary>
    public static readonly string FailureUrl = "/login?error=" + ErrorCodes.SignInFailed;

    /// <summary>The only <c>prompt</c> passed through (§4.123: the Create an account page).</summary>
    public const string PromptCreate = "create";

    /// <summary>The discovery document's path under the issuer.</summary>
    public const string DiscoveryPath = Tevrin.Platform.Domain.Accounts.WebSignInUrls.DiscoveryPath;

    /// <summary>The prefix of developer apps' client ids, which the web client's can't take.</summary>
    public const string AppClientIdPrefix = Tevrin.Platform.Domain.Apps.DeveloperAppRules.ClientIdPrefix;

    /// <summary>Development and Testing may use plain http and run without the secret; every other environment is production.</summary>
    public static bool IsDevelopmentEnvironment(string environmentName) =>
        string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
        || string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase);

    /// <summary>The problems that stop the API, in the order of the keys above; empty when it may start.</summary>
    public static IReadOnlyList<WebSignInProblem> Check(WebSignInOptions options, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(options);
        var development = IsDevelopmentEnvironment(environmentName);
        var loopbackHttp = !development && options.AllowLoopbackHttp;
        var problems = new List<WebSignInProblem>();

        if (!(development && string.IsNullOrWhiteSpace(options.Issuer))
            && UrlProblem(options.Issuer, requireHttps: !development, allowAnyHttp: false, loopbackHttp) is { } issuer)
        {
            problems.Add(new(IssuerKey, issuer));
        }

        if (!string.IsNullOrWhiteSpace(options.MetadataAddress)
            && UrlProblem(options.MetadataAddress, requireHttps: !development, allowAnyHttp: options.AllowHttpMetadata, loopbackHttp) is { } metadata)
        {
            problems.Add(new(MetadataAddressKey, metadata));
        }

        var clientId = options.WebClient.ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            problems.Add(new(ClientIdKey, $"is required: set it to {DefaultClientId}."));
        }
        else if (clientId.StartsWith(AppClientIdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add(new(ClientIdKey, $"must not start with {AppClientIdPrefix}, which developer apps use."));
        }

        if (!development && string.IsNullOrWhiteSpace(options.WebClient.ClientSecret))
        {
            problems.Add(new(ClientSecretKey, "is required outside Development: set the web client's secret (the same value on auth)."));
        }

        return problems;
    }

    /// <summary>The settings, when <see cref="Check"/> found no problem; else <see langword="null"/>.</summary>
    public static WebSignInSettings? Settings(WebSignInOptions options, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (Check(options, environmentName).Count > 0)
        {
            return null;
        }

        var issuer = new Uri(string.IsNullOrWhiteSpace(options.Issuer) ? DevelopmentIssuer : options.Issuer, UriKind.Absolute);
        var metadata = string.IsNullOrWhiteSpace(options.MetadataAddress) ? DiscoveryUri(issuer) : new Uri(options.MetadataAddress, UriKind.Absolute);
        var secret = string.IsNullOrWhiteSpace(options.WebClient.ClientSecret) ? null : options.WebClient.ClientSecret;
        return new WebSignInSettings(issuer, metadata, options.WebClient.ClientId, secret);
    }

    /// <summary>The issuer's discovery URL.</summary>
    public static Uri DiscoveryUri(Uri issuer)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        return new Uri(issuer.AbsoluteUri.TrimEnd('/') + "/" + DiscoveryPath, UriKind.Absolute);
    }

    /// <summary>FR-535: the redirect URI, <c>{App:PublicBaseUrl}/api/auth/oidc/callback</c>, never built from the request.</summary>
    public static string RedirectUri(string publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(publicBaseUrl);
        return publicBaseUrl.TrimEnd('/') + CallbackPath;
    }

    /// <summary>FR-535, FR-538: <c>/api/auth/signin?returnUrl=…</c> (and <c>prompt=create</c>).</summary>
    public static string SignInUrl(string returnUrl, bool create = false)
    {
        ArgumentNullException.ThrowIfNull(returnUrl);
        return SignInPath + "?returnUrl=" + Uri.EscapeDataString(returnUrl) + (create ? "&prompt=" + PromptCreate : string.Empty);
    }

    /// <summary>
    /// D-1.0.0-63: where a back-channel request goes. The discovery document names the endpoints under the public issuer;
    /// when the metadata comes from another origin (the private network), a request to the issuer's origin goes to the
    /// metadata address's origin instead, path unchanged. Any other URI is left alone.
    /// </summary>
    public static Uri Backchannel(Uri remote, WebSignInSettings settings)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(settings);
        var issuer = settings.Issuer;
        var metadata = settings.MetadataAddress;
        if (!SameOrigin(remote, issuer) || SameOrigin(issuer, metadata))
        {
            return remote;
        }

        return new UriBuilder(remote) { Scheme = metadata.Scheme, Host = metadata.Host, Port = metadata.Port }.Uri;
    }

    /// <summary>
    /// FR-535: whether an identity token is a signed JWS (three segments, a signature, and an <c>alg</c> other than
    /// <c>none</c>). The handler then checks the signature against the issuer's keys; an unsigned token is refused before.
    /// </summary>
    public static bool IsSignedJwt(string? token)
    {
        var parts = token?.Split('.');
        if (parts is not { Length: 3 } || parts[0].Length == 0 || parts[2].Length == 0)
        {
            return false;
        }

        try
        {
            var header = parts[0].Replace('-', '+').Replace('_', '/');
            header = header.PadRight(header.Length + ((4 - (header.Length % 4)) % 4), '=');
            using var json = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(header));
            return json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && json.RootElement.TryGetProperty("alg", out var alg)
                && alg.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrEmpty(alg.GetString())
                && !string.Equals(alg.GetString(), "none", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>Whether the process is the build-time OpenAPI generator (<c>Microsoft.Extensions.ApiDescription.Server</c>).</summary>
    public static bool IsBuildTimeGeneration =>
        string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, "GetDocument.Insider", StringComparison.Ordinal);

    private static bool SameOrigin(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
        && a.Port == b.Port;

    private static string? UrlProblem(string? value, bool requireHttps, bool allowAnyHttp, bool loopbackHttp)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "is required: set it to the auth host's public URL (https://…/).";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return "must be an absolute http or https URL.";
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return "must not have a query or a fragment.";
        }

        return requireHttps && uri.Scheme != Uri.UriSchemeHttps && !allowAnyHttp && !(loopbackHttp && uri.IsLoopback)
            ? "must be an https URL outside Development (plain http only on a loopback host with " + AllowLoopbackHttpKey + "=true; "
                + MetadataAddressKey + " also with " + AllowHttpMetadataKey + "=true)."
            : null;
    }
}

/// <summary>
/// FR-535: the OpenID Connect handler of <c>GET /api/auth/signin</c> and <c>/api/auth/oidc/callback</c>: the authorization
/// code flow with PKCE (S256), <c>response_mode=query</c> and the scopes <c>openid email profile</c>, as the confidential
/// client <c>tevrin-web</c>. The handler checks the identity token's issuer, audience, signature, nonce and lifetime; then
/// <see cref="CompleteAsync"/> signs in the <c>tevrin.auth</c> cookie exactly as before. It is never the default
/// challenge, and it never writes a cookie of its own besides the short-lived correlation and nonce cookies
/// (SameSite=Lax, HttpOnly, path <c>/api/auth</c>).
/// </summary>
public static partial class WebSignIn
{
    /// <summary>The protected-state item holding the sanitized return URL.</summary>
    public const string ReturnUrlItem = "tevrin.return_url";

    /// <summary>The named HttpClient whose primary handler carries the back channel (tests swap it for the auth host's).</summary>
    public const string BackchannelClientName = "tevrin-oidc";

    /// <summary>Reasons <see cref="CompleteAsync"/> refuses with (logged; never a token).</summary>
    private const string UnknownUser = "unknown_user";
    private const string LockedOut = "locked_out";
    private const string UnsignedToken = "unsigned_id_token";

    public static AuthenticationBuilder AddTevrinWebSignIn(this AuthenticationBuilder builder, WebSignInSettings settings)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(settings);
        builder.Services.AddSingleton(settings);
        builder.Services.AddHttpClient(BackchannelClientName);

        builder.AddOpenIdConnect(WebSignInRules.Scheme, "Tevrin", options =>
        {
            options.Authority = settings.Issuer.AbsoluteUri;
            options.MetadataAddress = settings.MetadataAddress.AbsoluteUri;
            options.RequireHttpsMetadata = settings.MetadataAddress.Scheme == Uri.UriSchemeHttps;
            options.ClientId = settings.ClientId;
            options.ClientSecret = settings.ClientSecret;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("email");
            options.Scope.Add("profile");
            options.CallbackPath = WebSignInRules.CallbackPath;
            // CompleteAsync signs into the application cookie itself; the external scheme is only the handler's required
            // sign-in target and is never written.
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.SaveTokens = false;
            options.GetClaimsFromUserInfoEndpoint = false;
            options.MapInboundClaims = false;
            options.UseTokenLifetime = false;
            options.DisableTelemetry = true;
            options.TokenValidationParameters.NameClaimType = "name";

            // The auth host → callback hop is a cross-site top-level GET, which Lax cookies survive.
            foreach (var cookie in new[] { options.CorrelationCookie, options.NonceCookie })
            {
                cookie.SameSite = SameSiteMode.Lax;
                cookie.HttpOnly = true;
                cookie.Path = WebSignInRules.CookiePath;
                cookie.IsEssential = true;
            }

            options.Events = new OpenIdConnectEvents
            {
                OnRedirectToIdentityProvider = RedirectToIdentityProviderAsync,
                // ASP.NET doesn't require a signature on a code-flow identity token; Tevrin does.
                OnTokenResponseReceived = context =>
                {
                    if (!WebSignInRules.IsSignedJwt(context.TokenEndpointResponse?.IdToken))
                    {
                        context.Fail(UnsignedToken);
                    }

                    return Task.CompletedTask;
                },
                // After the token, nonce (ValidateTokenResponse) and state checks: TokenValidated runs before the nonce check.
                OnTicketReceived = CompleteAsync,
                OnAccessDenied = context =>
                {
                    LogFailed(Logger(context.HttpContext), "access_denied");
                    context.Response.Redirect(WebSignInRules.FailureUrl);
                    context.HandleResponse();
                    return Task.CompletedTask;
                },
                OnRemoteFailure = context =>
                {
                    LogFailed(Logger(context.HttpContext), ReasonOf(context.Failure));
                    context.Response.Redirect(WebSignInRules.FailureUrl);
                    context.HandleResponse();
                    return Task.CompletedTask;
                },
            };
        });

        builder.Services.AddOptions<OpenIdConnectOptions>(WebSignInRules.Scheme)
            .Configure<IOptions<TevrinAuthOptions>, IHttpMessageHandlerFactory>((o, auth, handlers) =>
            {
                o.CorrelationCookie.SecurePolicy = auth.Value.Cookie.SecurePolicy;
                o.NonceCookie.SecurePolicy = auth.Value.Cookie.SecurePolicy;
                o.BackchannelHttpHandler = new IssuerBackchannelHandler(settings) { InnerHandler = handlers.CreateHandler(BackchannelClientName) };
            });
        return builder;
    }

    /// <summary>FR-535: starts the flow (a 302 to the authorize endpoint), or lands on the failure page when the auth host's
    /// metadata can't be read.</summary>
    public static async Task<IResult> ChallengeAsync(HttpContext http, string? returnUrl, string? prompt)
    {
        ArgumentNullException.ThrowIfNull(http);
        var target = ReturnUrls.Sanitize(returnUrl);
        var properties = new AuthenticationProperties { RedirectUri = target };
        properties.Items[ReturnUrlItem] = target;
        if (string.Equals(prompt, WebSignInRules.PromptCreate, StringComparison.Ordinal))
        {
            properties.SetParameter(OpenIdConnectParameterNames.Prompt, WebSignInRules.PromptCreate);
        }

        try
        {
            await http.ChallengeAsync(WebSignInRules.Scheme, properties);
            return TypedResults.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException)
        {
            LogFailed(Logger(http), "metadata_unavailable");
            return TypedResults.Redirect(WebSignInRules.FailureUrl);
        }
    }

    private static Task RedirectToIdentityProviderAsync(RedirectContext context)
    {
        // FR-535: the redirect URI comes from configuration, never from the request's host.
        var app = context.HttpContext.RequestServices.GetRequiredService<IOptions<AppOptions>>().Value;
        context.ProtocolMessage.RedirectUri = WebSignInRules.RedirectUri(app.PublicBaseUrl);
        context.ProtocolMessage.ResponseMode = OpenIdConnectResponseMode.Query;
        return Task.CompletedTask;
    }

    /// <summary>
    /// FR-535: the identity token, nonce and state checked out (<c>OnTicketReceived</c> runs after every protocol check).
    /// Finds the user by <c>sub</c>, refuses a missing or locked-out one (the failure page), signs in the
    /// <c>tevrin.auth</c> cookie (14 days sliding, security stamp) with a new XSRF token, and redirects to the sanitized
    /// return URL. The external scheme is never written.
    /// </summary>
    public static async Task CompleteAsync(TicketReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.HttpContext;
        var logger = Logger(http);
        context.HandleResponse();
        var users = http.RequestServices.GetRequiredService<UserManager<AppUser>>();
        var subject = context.Principal?.FindFirst("sub")?.Value;
        var user = Guid.TryParse(subject, out var userId) ? await users.FindByIdAsync(userId.ToString()) : null;
        if (user is null || await users.IsLockedOutAsync(user))
        {
            LogFailed(logger, user is null ? UnknownUser : LockedOut);
            http.Response.Redirect(WebSignInRules.FailureUrl);
            return;
        }

        await http.RequestServices.GetRequiredService<AccountService>().SignInAsync(http, user);
        LogSignedIn(logger, user.Id);
        string? returnUrl = null;
        context.Properties?.Items.TryGetValue(ReturnUrlItem, out returnUrl);
        http.Response.Redirect(ReturnUrls.Sanitize(returnUrl));
    }

    /// <summary>A reason safe to log: ours, or the failure's type (never its message, which could quote the request).</summary>
    private static string ReasonOf(Exception? failure) => failure switch
    {
        null => "unknown",
        AuthenticationFailureException { Message: UnsignedToken } known => known.Message,
        _ => failure.GetType().Name,
    };

    private static ILogger Logger(HttpContext http) =>
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(WebSignIn));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Web sign-in failed ({Reason})")]
    private static partial void LogFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} signed in through the auth host")]
    private static partial void LogSignedIn(ILogger logger, Guid userId);

    /// <summary>D-1.0.0-63: sends back-channel requests for the issuer's origin to the metadata address's origin.</summary>
    private sealed class IssuerBackchannelHandler(WebSignInSettings settings) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is { IsAbsoluteUri: true } uri)
            {
                request.RequestUri = WebSignInRules.Backchannel(uri, settings);
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}

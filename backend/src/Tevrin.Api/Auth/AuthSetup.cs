using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Tevrin.Api.Errors;
using Tevrin.Api.Logging;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Platform.Accounts;

namespace Tevrin.Api.Auth;

/// <summary>
/// Authentication and authorization (§2, D11, §8 NFR-SEC): Identity + cookie for the browser, Bearer API tokens for
/// the CLI, optional GitHub OAuth, the Admin policy, project access checks, antiforgery and auth rate limits.
/// </summary>
public static partial class AuthSetup
{
    public static WebApplicationBuilder AddTevrinAuth(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddOptions<TevrinAuthOptions>()
            .Bind(builder.Configuration.GetSection(TevrinAuthOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // FR-1, FR-533: Identity with the account rules shared with the auth host (Tevrin.Platform).
        services.AddTevrinIdentity();

        var githubEnabled = GitHubAuth.IsConfigured(builder.Configuration);
        services.AddSingleton(new GitHubAuthState(githubEnabled));

        var authentication = services.AddAuthentication(options =>
            {
                options.DefaultScheme = AuthConstants.SmartScheme;
                options.DefaultSignInScheme = IdentityConstants.ApplicationScheme;
            })
            .AddPolicyScheme(AuthConstants.SmartScheme, "Cookie or API token", options =>
                options.ForwardDefaultSelector = context => ApiTokenAuthenticationHandler.HasBearer(context.Request)
                    ? AuthConstants.ApiTokenScheme
                    : IdentityConstants.ApplicationScheme)
            .AddCookie(IdentityConstants.ApplicationScheme, ConfigureAuthCookie)
            .AddCookie(IdentityConstants.ExternalScheme, options =>
            {
                options.Cookie.Name = AuthConstants.ExternalCookieName;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(
                AuthConstants.ApiTokenScheme, null);
        // D-V2-7: always registered; the handler uses the Tevrin GitHub App once one exists, else the 0.1.0 OAuth App (if any).
        authentication.AddTevrinGitHub(builder.Configuration);

        // FR-535: the OpenID Connect client of the auth host (never the default challenge). With settings that stop the
        // API (Program checks WebSignInProblems), it is registered with the dev loop's issuer so the host still builds.
        authentication.AddTevrinWebSignIn(WebSignInSettingsFor(builder));
        services.AddIdpHandoff();

        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IOptions<TevrinAuthOptions>>((o, auth) => o.Cookie.SecurePolicy = auth.Value.Cookie.SecurePolicy);
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ExternalScheme)
            .Configure<IOptions<TevrinAuthOptions>>((o, auth) => o.Cookie.SecurePolicy = auth.Value.Cookie.SecurePolicy);

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthConstants.AdminPolicy, policy => policy.RequireAuthenticatedUser().AddRequirements(new AdminRequirement()))
            .AddPolicy(AuthConstants.BrowserSessionPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context => !context.User.HasClaim(c => c.Type == AuthConstants.TokenIdClaim)));
        services.AddScoped<IAuthorizationHandler, AdminRequirementHandler>();

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AuthConstants.XsrfHeaderName;
            options.Cookie.Name = AuthConstants.AntiforgeryCookieName;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>()
            .Configure<IOptions<TevrinAuthOptions>>((o, auth) => o.Cookie.SecurePolicy = auth.Value.Cookie.SecurePolicy);

        services.AddRateLimiter(ConfigureRateLimits);

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<SystemRoleLookup>();
        services.AddScoped<IProjectAccess, ProjectAccess>();
        services.AddScoped<AccountService>();
        return builder;
    }

    /// <summary>FR-535: the problems with the web client's settings that stop the API (none while the build writes the
    /// contract).</summary>
    public static IReadOnlyList<WebSignInProblem> WebSignInProblems(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        return WebSignInRules.IsBuildTimeGeneration ? [] : WebSignInRules.Check(WebSignInOptionsFrom(configuration), environment.EnvironmentName);
    }

    private static WebSignInOptions WebSignInOptionsFrom(IConfiguration configuration) =>
        configuration.GetSection(WebSignInOptions.SectionName).Get<WebSignInOptions>() ?? new WebSignInOptions();

    private static WebSignInSettings WebSignInSettingsFor(WebApplicationBuilder builder) =>
        WebSignInRules.Settings(WebSignInOptionsFrom(builder.Configuration), builder.Environment.EnvironmentName)
        ?? new WebSignInSettings(new Uri(WebSignInRules.DevelopmentIssuer), WebSignInRules.DiscoveryUri(new Uri(WebSignInRules.DevelopmentIssuer)), WebSignInRules.DefaultClientId, null);

    /// <summary>Pipeline order: authenticate → user log scope → rate limits → authorize →
    /// antiforgery.</summary>
    public static WebApplication UseTevrinAuth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            // NFR-OBS: every log line written while handling an authenticated request carries the user id.
            if (context.User.GetUserId() is not { } userId)
            {
                await next(context);
                return;
            }

            System.Diagnostics.Activity.Current?.SetTag(TevrinTelemetry.UserIdTag, userId.ToString());
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Tevrin.Api.Request");
            using (logger.BeginScope(new Dictionary<string, object> { ["UserId"] = userId }))
            {
                await next(context);
            }
        });
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseTevrinAntiforgery();
        return app;
    }

    private static void ConfigureAuthCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = AuthConstants.AuthCookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.IsEssential = true;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            // An API answers 401/403 with ProblemDetails; it never redirects to a login page.
            OnRedirectToLogin = context => ApiProblems.WriteAsync(context.HttpContext, ErrorCodes.Unauthenticated, "Sign in to continue."),
            OnRedirectToAccessDenied = context => ApiProblems.WriteAsync(context.HttpContext, ErrorCodes.Forbidden, "You don't have permission to do that."),
            OnRedirectToLogout = context =>
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            },
            // FR-588: the account's security stamp is checked on every request (then Identity's 30-minute validator).
            OnValidatePrincipal = SessionStampCheck.ValidatePrincipalAsync,
        };
    }

    private static void ConfigureRateLimits(RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy(AuthConstants.WebhookRateLimit, context =>
            PerIpPerMinute(context, o => o.WebhookPerMinute, AuthConstants.WebhookRateLimit));
        // FR-457, FR-460: per signed-in user (the endpoints require one; an anonymous request is partitioned by IP and gets 401).
        options.AddPolicy(AuthConstants.ToolTestRateLimit, context =>
            PerUserPerMinute(context, o => o.ToolTestPerMinute, AuthConstants.ToolTestRateLimit));
        options.AddPolicy(AuthConstants.PipelineValidateRateLimit, context =>
            PerUserPerMinute(context, o => o.PipelineValidatePerMinute, AuthConstants.PipelineValidateRateLimit));
        options.AddPolicy(AuthConstants.RuleTestRateLimit, context =>
            PerUserPerMinute(context, o => o.RuleTestPerMinute, AuthConstants.RuleTestRateLimit));
        options.AddPolicy(AuthConstants.MarketplaceSearchRateLimit, context =>
            PerUserPerMinute(context, o => o.MarketplaceSearchPerMinute, AuthConstants.MarketplaceSearchRateLimit));
        options.AddPolicy(AuthConstants.VerifyEmailRateLimit, context =>
            PerUserPerMinute(context, o => o.VerifyEmailPerMinute, AuthConstants.VerifyEmailRateLimit));
        options.AddPolicy(AuthConstants.VerifyEmailConfirmRateLimit, context =>
            PerIpPerMinute(context, o => o.VerifyEmailConfirmPerMinute, AuthConstants.VerifyEmailConfirmRateLimit));
        options.AddPolicy(AuthConstants.PackInviteRateLimit, context =>
            PerUserPerMinute(context, o => o.PackInvitePerMinute, AuthConstants.PackInviteRateLimit));
        // FR-589: each upload decodes a picture (up to 4096 × 4096 px), so a user gets a few per 10 minutes.
        options.AddPolicy(AuthConstants.AvatarUploadRateLimit, context =>
            PerUser(context, o => o.AvatarUploadsPer10Minutes, TimeSpan.FromMinutes(10), AuthConstants.AvatarUploadRateLimit));
        // FR-592: each test sends one real message to the channel's address.
        options.AddPolicy(AuthConstants.NotificationChannelTestRateLimit, context =>
            PerUserPerMinute(context, o => o.NotificationChannelTestPerMinute, AuthConstants.NotificationChannelTestRateLimit));
        options.OnRejected = async (context, _) =>
        {
            var http = context.HttpContext;
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                http.Response.Headers.RetryAfter =
                    ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            }

            var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuthSetup));
            LogRateLimited(logger, LogPaths.Redact(http.Request.Path));
            await ApiProblems.WriteAsync(http, ErrorCodes.RateLimited, "Too many attempts. Try again shortly.");
        };
    }

    /// <summary>Fixed 1-minute window per client IP. Behind proxies the IP comes from X-Forwarded-For
    /// (ASPNETCORE_FORWARDEDHEADERS_ENABLED, trusted hops per ForwardedHeaders:ForwardLimit, FR-105).</summary>
    private static RateLimitPartition<string> PerIpPerMinute(
        HttpContext context, Func<TevrinAuthOptions.RateLimitSettings, int> limit, string policy)
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<TevrinAuthOptions>>().Value.RateLimits;
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{ip}", _ => PerMinute(limit(settings)));
    }

    /// <summary>Fixed 1-minute window per signed-in user (by IP when the request has none).</summary>
    private static RateLimitPartition<string> PerUserPerMinute(
        HttpContext context, Func<TevrinAuthOptions.RateLimitSettings, int> limit, string policy) =>
        PerUser(context, limit, TimeSpan.FromMinutes(1), policy);

    /// <summary>A fixed <paramref name="window"/> per signed-in user (by IP when the request has none), with no queue.</summary>
    private static RateLimitPartition<string> PerUser(
        HttpContext context, Func<TevrinAuthOptions.RateLimitSettings, int> limit, TimeSpan window, string policy)
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<TevrinAuthOptions>>().Value.RateLimits;
        var caller = context.User.GetUserId()?.ToString() ?? $"ip:{context.Connection.RemoteIpAddress}";
        return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{caller}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit(settings),
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }

    /// <summary>A fixed one-minute window of <paramref name="permits"/> requests, with no queue.</summary>
    public static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit exceeded for {Path}")]
    private static partial void LogRateLimited(ILogger logger, string path);
}

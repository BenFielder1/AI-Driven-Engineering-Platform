using Npgsql;
using Tevrin.Auth.Account;
using Tevrin.Auth.Configuration;
using Tevrin.Auth.Hardening;
using Tevrin.Auth.Pruning;
using Tevrin.Auth.Server;
using Tevrin.Hosting;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Auth;

/// <summary>
/// FR-468 (1.0.0): the auth host. OpenIddict Server on the one database, started with TEVRIN_HOST=auth (FR-478). From
/// FR-530–FR-534 it is also the OpenID Connect sign-in server of Tevrin web: the code flow, the sign-in pages and the
/// <c>tevrin.idp</c> session.
/// An explicit entry point in a namespace (not top-level statements), so its <c>Program</c> doesn't clash with the API's
/// public <c>Program</c> in test projects that reference both hosts.
/// </summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Logging (JSON console, redacted request scope), tracing and metrics, ProblemDetails for non-OAuth errors and
        // forwarded headers (FR-105): the shared hosting library (FR-431). OAuth answers keep their own wire format (§6).
        builder.AddTevrinHosting(new TevrinHostingOptions
        {
            ServiceName = "tevrin-auth",
            HealthPathPrefix = "/health",
            ReadySummary = "Readiness: the database is reachable and all EF Core migrations are applied.",
            MeterSources = [AuthTelemetry.MeterName],
            ConfigureTracing = tracing => tracing.AddNpgsql(),
            DefaultErrorCodeFor = _ => null,
        });

        // FR-477: no request body or secret is logged. OpenIddict logs whole requests at Information; only its warnings and
        // errors are kept, whatever the configuration says (a code filter registered last wins).
        builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = 64 * 1024;
        });

        builder.Services.AddSingleton(TimeProvider.System);

        // FR-471, D-1.0.0-17: the one TevrinDbContext (with the OpenIddict entities), without api's Data Protection key ring
        // or secret protector (FR-477, D-1.0.0-75): auth has its own ring for its cookie (FR-534, AuthKeyRing).
        builder.Services.AddTevrinDatabase();
        builder.Services.AddOptions<AuthServerOptions>().BindConfiguration(AuthServerOptions.SectionName);
        builder.Services.AddOptions<AuthAppOptions>().BindConfiguration(AuthAppOptions.SectionName);

        // FR-468, FR-469, FR-531: the issuer, the keys and the web client are decided before OpenIddict is configured;
        // problems stop the host below.
        var authOptions = builder.Configuration.GetSection(AuthServerOptions.SectionName).Get<AuthServerOptions>() ?? new AuthServerOptions();
        var appOptions = builder.Configuration.GetSection(AuthAppOptions.SectionName).Get<AuthAppOptions>() ?? new AuthAppOptions();
        var startup = AuthStartup.Prepare(authOptions, builder.Environment.EnvironmentName, appOptions);
        if (startup.CanStart)
        {
            builder.Services.AddTevrinAuthServer(startup, allowPlainHttp: AuthConfigurationRules.AllowsPlainHttp(authOptions, builder.Environment.EnvironmentName));

            // FR-532–FR-534: accounts, the tevrin.idp session, the sign-in pages and the key ring.
            builder.Services.AddAuthAccounts(startup, builder.Environment.EnvironmentName);
        }

        builder.Services.AddAuthRateLimits();
        builder.Services.AddSingleton<OpenIddictPruningService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OpenIddictPruningService>());
        builder.Services.AddHealthChecks()
            .AddCheck<DatabaseReadyHealthCheck>("database", tags: [HealthEndpoints.ReadyTag]);

        var app = builder.Build();

        // FR-469: outside Development and Testing, no certificate (or no issuer) stops the host: one error line per setting,
        // naming it and never its value, then exit code 1.
        if (!startup.CanStart)
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(AuthStartupLog.Category);
            foreach (var problem in startup.Problems)
            {
                AuthStartupLog.Refused(logger, problem.Key, problem.Message);
            }

            // One line per setting, from the logger only (FR-469). The JSON console logger writes from a background queue;
            // disposing the app disposes it, which drains the queue before the process exits.
            await app.DisposeAsync();
            return 1;
        }

        app.UseRequestLogScope();
        app.UseExceptionHandler();
        app.UseNoStoreHeaders();
        app.UseTevrinSecurityHeaders();
        app.UseAuthPageHeaders();

        // FR-532: the pages' one stylesheet and the logo (wwwroot); no script.
        app.UseStaticFiles();
        app.UseClientIdentification();
        app.UseRateLimiter();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHealthEndpoints();
        app.MapRegistrationEndpoint();
        app.MapAuthorizeEndpoints();
        app.MapRazorPages();
        app.MapExternalSignInStart(string.Equals(app.Environment.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)); // FR-537

        await app.RunAsync();
        return 0;
    }
}

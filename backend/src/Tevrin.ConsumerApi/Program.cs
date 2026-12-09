using System.Text.Json.Serialization;
using Npgsql;
using Tevrin.ConsumerApi.Configuration;
using Tevrin.ConsumerApi.Errors;
using Tevrin.ConsumerApi.Hardening;
using Tevrin.ConsumerApi.OpenApi;
using Tevrin.ConsumerApi.Runs;
using Tevrin.ConsumerApi.Security;
using Tevrin.ConsumerApi.Workflows;
using Tevrin.Engine.Api;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Hosting;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Packs.Hosting;
using Tevrin.Platform.Consumer;
using Tevrin.Platform.Json;
using Tevrin.Platform.Runs;

namespace Tevrin.ConsumerApi;

/// <summary>
/// FR-489 (1.0.0): the consumer API host. <c>/v1/*</c> for developer apps with the auth host's access tokens, and the
/// health endpoints; started with TEVRIN_HOST=consumer (FR-501), dev port 5082. It registers the official packs and reads
/// user pack versions so it can describe them and start runs of them, but runs no job worker: runs execute on <c>api</c>.
/// An explicit entry point in a namespace (not top-level statements), so its <c>Program</c> doesn't clash with the API's
/// in test projects that reference several hosts.
/// </summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Logging (JSON console, redacted request scope), tracing and metrics, ProblemDetails with errorCode and forwarded
        // headers: the shared hosting library (FR-431). Nothing logs the Authorization header: the hosting request scope
        // holds only the request id and the path, and the framework's request logging is off (FR-495).
        builder.AddTevrinHosting(new TevrinHostingOptions
        {
            ServiceName = "tevrin-consumer-api",
            HealthPathPrefix = "/health",
            ReadySummary = "Readiness: the database is reachable, all EF Core migrations are applied and the official packs loaded.",
            MeterSources = [ConsumerTelemetry.MeterName],
            ConfigureTracing = tracing => tracing.AddNpgsql(),
            DefaultErrorCodeFor = ConsumerProblems.DefaultCodeFor,
        });

        // OpenIddict logs whole requests at Information; only its warnings and errors are kept (no token in a log).
        builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = ConsumerHardening.MaxRequestBodyBytes; // FR-495: 1 MB
        });
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;

            // FR-493: engine and domain enums on the wire as the API writes them (snake_case: waiting_on_gate, advisory).
            o.SerializerOptions.Converters.Add(new DomainEnumJsonConverter());
        });
        builder.Services.AddSingleton(TimeProvider.System);

        // The one database, without Data Protection (FR-502): the consumer API never reads an encrypted column.
        builder.Services.AddTevrinDatabase();

        // FR-489, FR-433: the official packs and the pipeline registry (definitions and schemas to describe and validate);
        // no job handler and no worker is registered here.
        builder.Services.AddPipelineRegistry();
        builder.Services.AddOfficialPacks();
        builder.Services.AddTevrinConsumerPlatform();

        // FR-492–FR-494, FR-499: starting, reading and acting on runs (the engine's starter, control and readers); jobs are
        // queued for api's worker, and committed project events are relayed to api with NOTIFY tevrin_live.
        builder.Services.AddTevrinConsumerRuns();
        builder.Services.AddTevrinEngineApi();
        builder.Services.AddScoped<RunLogQueries>();
        builder.Services.AddScoped<IPipelineTransitionSource, NoSdlcTransitions>();
        builder.Services.AddScoped<IConsumerRunLocator, ConsumerRunLocator>();

        // FR-495, §4.113: limits, validated at start-up.
        builder.Services.AddValidatedOptions<ConsumerLimitOptions>(ConsumerLimitOptions.SectionName);
        builder.Services.AddConsumerRateLimits();

        // FR-489: token validation is configured from accepted settings only; problems stop the host below.
        var authOptions = builder.Configuration.GetSection(ConsumerAuthOptions.SectionName).Get<ConsumerAuthOptions>() ?? new ConsumerAuthOptions();
        var problems = ConsumerConfigurationRules.Check(authOptions, builder.Environment.EnvironmentName);
        var settings = ConsumerConfigurationRules.Settings(authOptions, builder.Environment.EnvironmentName);
        builder.Services.AddAuthentication();
        if (settings is not null)
        {
            builder.Services.AddConsumerTokenValidation(settings);
        }

        builder.Services.AddConsumerOpenApi(settings?.Issuer); // FR-496
        builder.Services.AddHealthChecks()
            .AddCheck<DatabaseReadyHealthCheck>("database", tags: [HealthEndpoints.ReadyTag])
            .AddCheck<PipelineDefinitionsHealthCheck>("pipeline-definitions", tags: [HealthEndpoints.ReadyTag]);

        var app = builder.Build();

        // FR-489: without the issuer or the audience (or with an http one outside Development) the host stops: one error
        // line per setting, naming it and never its value, then exit code 1. The build-time contract generator runs the
        // host without settings, only to read its endpoints (FR-496).
        if (problems.Count > 0 && !ConsumerOpenApi.IsBuildTimeGeneration)
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(ConsumerStartupLog.Category);
            foreach (var problem in problems)
            {
                ConsumerStartupLog.Refused(logger, problem.Key, problem.Message);
            }

            // The JSON console logger writes from a background queue; disposing the app drains it before the exit.
            await app.DisposeAsync();
            return 1;
        }

        app.UseRequestLogScope();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseTevrinSecurityHeaders();
        app.UseNoStore();
        app.UseRequestBodyCap();
        app.UseConsumerRequestCounter();
        app.UseAuthentication();
        app.UseRateLimiter();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi("/openapi/{documentName}.json");
        }

        app.MapHealthEndpoints();

        // FR-490: every /v1 route is decided by §4.111 before its handler runs.
        app.MapGroup("/v1")
            .AddEndpointFilter<ConsumerAuthorizationFilter>()
            .MapWorkflowEndpoints()
            .MapRunEndpoints();

        await app.RunAsync();
        return 0;
    }
}

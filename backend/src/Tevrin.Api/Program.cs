using System.Text.Json.Serialization;
using Npgsql;
using Tevrin.Api.Agents;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Account;
using Tevrin.Api.Features.Activity;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Analysis;
using Tevrin.Api.Features.Approvals;
using Tevrin.Api.Features.Apps;
using Tevrin.Api.Features.Artifacts;
using Tevrin.Api.Features.Auth;
using Tevrin.Api.Features.Bitbucket;
using Tevrin.Api.Features.BuildChecks;
using Tevrin.Api.Features.Connections;
using Tevrin.Api.Features.Databases;
using Tevrin.Api.Features.Deployments;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Gates;
using Tevrin.Api.Features.Git;
using Tevrin.Api.Features.GitHub;
using Tevrin.Api.Features.GitLab;
using Tevrin.Api.Features.Lifecycle;
using Tevrin.Api.Features.Live;
using Tevrin.Api.Features.Llm;
using Tevrin.Api.Features.Notifications;
using Tevrin.Api.Features.Packs;
using Tevrin.Api.Features.PipelineRuns;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Refinement;
using Tevrin.Api.Features.Release;
using Tevrin.Api.Features.Review;
using Tevrin.Api.Features.Rollback;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Features.Tokens;
using Tevrin.Api.Features.Trackers;
using Tevrin.Api.Features.Versions;
using Tevrin.Api.Health;
using Tevrin.Api.Jobs;
using Tevrin.Api.Json;
using Tevrin.Api.Logging;
using Tevrin.Api.Pipelines;
using Tevrin.Api.Seed;
using Tevrin.Engine.Api;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Hosting;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Configuration;
using Tevrin.Infrastructure.MarketData.Alpaca;
using Tevrin.Infrastructure.MarketData.Polymarket;
using Tevrin.Packs;
using Tevrin.Platform.Access;
using Tevrin.Platform.Json;
using Tevrin.Platform.Packs;
using Tevrin.Platform.Runs;

var builder = WebApplication.CreateBuilder(args);

// Logging (JSON console, redacted request scope), tracing and metrics, ProblemDetails with errorCode + traceId (§6) and
// forwarded headers (FR-105): the shared hosting library (FR-431).
builder.AddTevrinHosting(new TevrinHostingOptions
{
    ServiceName = "tevrin-api",
    HealthPathPrefix = "/api/health",
    ReadySummary = "Readiness: the database is reachable and all EF Core migrations are applied.",
    // Approval links carry their token in the path (FR-48, NFR-SEC): logs and spans record the redacted path.
    SensitivePathPrefixes = LogPaths.Prefixes,
    // NFR-OBS: job and agent-run spans, tagged tevrin.project_id / tevrin.job_id / tevrin.run_id like their log scopes;
    // §8: stage-execution and agent-stage spans from the engine.
    TraceSources = [TevrinTelemetry.SourceName, Tevrin.Engine.Runtime.EngineTelemetry.SourceName],
    // FR-521: the rule counters (evaluations, findings, limit hits per pack).
    MeterSources = [Tevrin.Engine.Runtime.Rules.RuleTelemetry.MeterName],
    // Notification requests are left out: Slack and Teams webhook URLs are credentials (NFR-SEC).
    TraceHttpClientRequest = request => !NotificationHttp.IsNotificationRequest(request),
    ConfigureTracing = tracing => tracing.AddNpgsql(),
    DefaultErrorCodeFor = ApiProblems.DefaultCodeFor,
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddValidation();

// Domain enums on the wire use the snake_case names of SPEC.md and the database ("admin", "in_progress");
// numbers are plain JSON numbers (not "number or numeric string").
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new DomainEnumJsonConverter());
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "Tevrin API";
        document.Info.Version = "v1";
        return Task.CompletedTask;
    });
    options.AddSchemaTransformer<ProblemDetailsSchemaTransformer>();
    options.AddSchemaTransformer<WireEnumSchemaTransformer>();
    options.AddSchemaTransformer<FreeFormObjectSchemaTransformer>();
    // SignalR message schemas (FR-46) aren't reachable from any operation; add them to components.
    options.AddDocumentTransformer<LiveContractDocumentTransformer>();
    // XML-doc descriptions carry the source file's line endings; normalise every description on the finished document
    // (component schemas, property wrappers, parameters, bodies, responses) so api.json is identical on Windows and CI.
    options.AddDocumentTransformer<LineEndingDocumentTransformer>();
});
builder.Services.AddSingleton(TimeProvider.System);

// FR-432: persistence (the context, its interceptors, the secret protector) and the rest of the infrastructure.
builder.Services.AddTevrinInfrastructure(builder.Configuration);
builder.AddTevrinAuth();
builder.Services.AddScoped<ProjectCreator>();
builder.Services.AddScoped<EngineProjectCreator>(); // FR-441
builder.Services.AddScoped<Tevrin.Api.Features.Packs.UserPackEditor>(); // FR-452–FR-459
builder.Services.AddSingleton<Tevrin.Api.Features.Packs.OfficialPackContents>(); // FR-624 (1.1.0)
builder.Services.AddSingleton<Tevrin.Api.Features.Packs.DataSourceTestLimiter>(); // FR-457, FR-516: real-fetch rule tests
builder.Services.AddDeveloperApps(); // FR-472–FR-475: developer apps, their OpenIddict clients and initial access tokens
builder.Services.AddTevrinPackPublishing(); // FR-479–FR-481, FR-484: publishing, listings and the official pack sync
builder.Services.AddTevrinMarketplace(); // FR-482, FR-483, FR-485: invites, email verification, the marketplace
builder.Services.AddSingleton<IAvatarImageProcessor>(_ => new SkiaAvatarImageProcessor()); // FR-589: profile pictures
builder.Services.AddTevrinAppAccess(); // FR-486–FR-488, FR-523: access grants, blocking, the publisher's view, apps' secret values
builder.Services.AddTevrinAppRuns(); // FR-497, FR-500: app runs, workspaces, the LLM binding, the idempotency sweep
builder.Services.AddTevrinAppWebhooks(); // FR-498: app webhooks, their deliveries and the paused notice
// FR-456 (M91): HTTP tool settings (Tools:Http: DeniedHosts, AllowPrivateNetworks; true in Development).
builder.Services.Configure<Tevrin.Engine.Runtime.Tools.HttpToolOptions>(builder.Configuration.GetSection(Tevrin.Engine.Runtime.Tools.HttpToolOptions.SectionName));

// The Tevrin GitHub App (FR-80–FR-83, FR-86): connections, the repo picker, project repositories and the manifest flow.
builder.Services.AddScoped<GitHubConnections>();
builder.Services.AddScoped<GitHubRepoService>();
builder.Services.AddSingleton<GitHubManifestStates>();
builder.Services.AddScoped<GitHubAppAdmin>();
builder.Services.AddScoped<DeadLetterService>();

// GitLab instances, sign-in and connect, connections and the repo picker (FR-130–FR-132).
builder.Services.AddGitLab();

// FR-603: the models a connection's key can use, kept an hour per connection.
builder.Services.AddLlmConnectionModels();

// Bitbucket consumer, sign-in and connect, connections and the repo picker (FR-133–FR-135).
builder.Services.AddBitbucket();

// Lifecycle, gates and background work (FR-11–FR-14, §4.9).
builder.Services.AddScoped<LifecycleSnapshotLoader>();
builder.Services.AddScoped<LifecycleWriter>();
builder.Services.AddScoped<LifecycleService>();
builder.Services.AddScoped<RollbackWriter>();
builder.Services.AddScoped<GateService>();
builder.Services.AddScoped<GateReader>();
builder.Services.AddPipelineApiHost(); // FR-299–FR-303: the engine's generic API (Tevrin.Engine.Api)
builder.Services.AddHostedService<Tevrin.Api.Features.Execution.StepCheckoutStartup>(); // FR-632: before the job worker (AddTevrinJobs)
builder.Services.AddTevrinJobs();
builder.Services.AddSdlcJobHandlers();

// Pipeline definitions (FR-275–FR-278, FR-290): the SDLC pack, its guards and providers. Loaded, validated and
// health-checked only; lifecycle decisions still go through the SDLC state machine (M58).
builder.Services.AddSdlcPipeline();
builder.Services.AddOfficialPacks(); // FR-433: the coach, careers, studio, forecasting and markets packs (Tevrin.Packs)
builder.Services.AddPolymarketMarketData(); // FR-408: the forecasting desk's read-only Polymarket adapter
builder.Services.AddAlpacaMarketData(); // FR-419: the market research desk's read-only Alpaca adapter

// Artifacts: versions, approval, cascade, integrity, diff (FR-16–FR-21).
builder.Services.AddScoped<ArtifactIntegrityGuard>();
builder.Services.AddScoped<ArtifactReader>();
builder.Services.AddScoped<ArtifactService>();
builder.Services.AddScoped<AgentDraftWriter>();

// Agents (FR-22–FR-26, FR-320): job handlers run agents on the engine runner (AddAgentJobs → AddSdlcAgentExtensions);
// providers and prompts come from Tevrin.Infrastructure.
builder.Services.AddScoped<AgentRepoContext>();
builder.Services.AddScoped<IJobEndedHook, AgentRunJobEndedHook>();

// Refinement, specification and planning agents (FR-27–FR-30): job handlers, refinement rounds and execution steps.
builder.Services.AddAgentJobs();
builder.Services.AddScoped<RefinementService>();

// Execution runner (FR-31–FR-37): step jobs, Guardian, commits on the project branch, pause/resume.
builder.Services.AddExecution();
builder.Services.AddPullRequests();
builder.Services.AddBuildChecks();
builder.Services.AddReview();

// Release and rollback (FR-42–FR-45): the release job, retries, rollback, history and versions.
builder.Services.AddReleases();
builder.Services.AddMergeReadiness();
builder.Services.AddScoped<RollbackService>();
builder.Services.AddReleaseVersions();

// FR-180–FR-185: the Stack Analyst, its trigger after the Repository Analyst, and the Analysis page.
builder.Services.AddStackAnalysis();

// Vercel deployments (FR-87–FR-91, §4.15): settings, env sync, previews, production and the poll job.
builder.Services.AddDeployments();

// Platform connections (FR-142): Vercel, Netlify, Cloudflare, Render, Railway and Supabase tokens and picker data.
builder.Services.AddScoped<PlatformConnectionService>();

// Issue trackers (FR-165–FR-173): browsing with personal connections, project imports and the import job.
builder.Services.AddTrackers();


// Stack compositions on projects and versions, Settings → Stack and import detection (FR-114–FR-119).
builder.Services.AddProjectStacks();

// Notifications (FR-47–FR-49, FR-15): fan-out job, channels, delivery retries, gate reminders, one-click approval links.
builder.Services.AddNotifications();

// Live project updates over SignalR (FR-46).
builder.Services.AddTevrinLive();
builder.Services.AddLiveOriginCheck();
builder.Services.AddOptions<SeedOptions>().BindConfiguration(SeedOptions.SectionName);
builder.Services.AddHostedService<DevSeeder>();
builder.Services.AddSingleton<Tevrin.Api.Health.BuildRunsReport>();
builder.Services.AddHostedService<Tevrin.Api.Health.BuildRunsStartupCheck>(); // FR-615
builder.Services.AddHealthChecks()
    .AddCheck<Tevrin.Infrastructure.Persistence.DatabaseReadyHealthCheck>("database", tags: [HealthEndpoints.ReadyTag])
    .AddCheck<Tevrin.Api.Health.GitHealthCheck>("git", tags: [HealthEndpoints.ReadyTag]) // FR-637
    .AddCheck<StackCatalogHealthCheck>("stack-catalog", tags: [HealthEndpoints.ReadyTag])
    .AddCheck<PipelineDefinitionsHealthCheck>("pipeline-definitions", tags: [HealthEndpoints.ReadyTag])
    .AddCheck<Tevrin.Api.Health.BuildRunsHealthCheck>("build-runs", tags: [HealthEndpoints.ReadyTag]); // FR-615

var app = builder.Build();

// FR-368 (§4.85): a pre-0.8.0 config name set without its Tevrin name (e.g. ConnectionStrings__Tevrin) stops the API:
// one error line naming both, then exit code 1, so a missed rename can't quietly lose the database.
if (!LegacyConfigNames.CheckAtStartup(app.Configuration, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tevrin.Api.Configuration")))
{
    // The JSON console logger writes from a background queue: dispose the app so the line is flushed, and write the same
    // text to stderr so it is never lost.
    await Console.Error.WriteLineAsync(LegacyConfigNames.RefusalMessage(app.Configuration));
    await app.DisposeAsync();
    return 1;
}

// FR-535 (D-1.0.0-85): the web client's settings (Auth:Issuer outside Development and Testing, the client secret, the
// metadata address); FR-539 (D-1.0.0-76): the testing sign-in seam's E2E mode outside Development and Testing. Each problem
// is one error line naming the setting (never its value), then exit code 1.
var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tevrin.Api.Configuration");
var webSignInProblems = AuthSetup.WebSignInProblems(app.Configuration, app.Environment);
var testingSeam = TestingSignIn.Decide(app.Configuration, app.Environment);
if (webSignInProblems.Count > 0 || testingSeam == TestingSeamDecision.Refused)
{
    var lines = webSignInProblems.Select(p => p.LogLine).ToList();
    if (testingSeam == TestingSeamDecision.Refused)
    {
        lines.Add(TestingSignIn.RefusalMessage);
    }

    foreach (var line in lines)
    {
        StartupLog.Refused(startupLogger, line);
        await Console.Error.WriteLineAsync(line);
    }

    await app.DisposeAsync();
    return 1;
}

app.UseRequestLogScope();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseLiveOriginCheck();
app.UseTevrinAuth();
app.UseProjectLogScope();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/openapi/{documentName}.json");
}

app.MapHealthEndpoints();
app.MapAuthEndpoints();
if (testingSeam == TestingSeamDecision.Mapped)
{
    app.MapTestingSignIn(); // FR-539: Testing, or Development with the E2E mode; never in api.json
}

app.MapEmailVerificationEndpoints(); // FR-483
app.MapAccountEndpoints(); // FR-589, FR-590: profile picture and preferences
app.MapApiTokenEndpoints();
app.MapLlmConnectionEndpoints();
app.MapLlmProviderEndpoints();
app.MapPlatformConnectionEndpoints();
app.MapTrackerEndpoints();
app.MapGitHubEndpoints();
app.MapGitLabEndpoints();
app.MapBitbucketEndpoints();
app.MapAdminUserEndpoints();
app.MapAdminOperationsEndpoints();
app.MapAdminIntegrationEndpoints();
app.MapAdminPackEndpoints(); // FR-484
app.MapProjectEndpoints();
app.MapEngineProjectEndpoints(); // FR-441
app.MapUserPackEndpoints(); // FR-452–FR-459
app.MapPackEndpoints(); // FR-441, FR-451
app.MapMarketplaceEndpoints(); // FR-485
app.MapDeveloperAppEndpoints(); // FR-472–FR-475
app.MapAppAccessEndpoints(); // FR-486, FR-487, FR-523
app.MapAppRunEndpoints(); // FR-497, FR-500
app.MapAppWebhookEndpoints(); // FR-498
app.MapRuleCatalogueEndpoints(); // FR-520
app.MapProjectMemberEndpoints();
app.MapProjectSettingsEndpoints();
app.MapDeploymentEndpoints();
app.MapDatabaseEndpoints();
app.MapLifecycleEndpoints();
app.MapActivityEndpoints();
app.MapArtifactEndpoints();
app.MapRefinementEndpoints();
app.MapAnalysisEndpoints();
app.MapExecutionEndpoints();
app.MapBuildCheckEndpoints();
app.MapGitEndpoints();
app.MapReviewEndpoints();
app.MapReleaseEndpoints();
app.MapRollbackEndpoints();
app.MapVersionEndpoints();
app.MapStackEndpoints();
app.MapNotificationEndpoints();
app.MapNotificationRuleEndpoints(); // FR-591: the notification table
app.MapPersonalChannelEndpoints(); // FR-592: personal channels
app.MapApprovalEndpoints();
app.MapPipelineEndpoints();
app.MapPipelineRunEndpoints();
// FR-337: signed by the caller, no session: exempt from the cookie antiforgery check (only this route).
app.MapPipelineHookEndpoint().SkipAntiforgery().RequireRateLimiting(AuthConstants.WebhookRateLimit);
app.MapLiveEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can reach it.</summary>
public partial class Program;

/// <summary>Start-up refusals written before the API exits.</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Critical, Message = "{Line}")]
    public static partial void Refused(ILogger logger, string line);
}

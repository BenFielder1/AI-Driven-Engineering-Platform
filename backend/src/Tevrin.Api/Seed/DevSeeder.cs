using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Api.Seed;

/// <summary>DEP-2 dev seed settings (section <c>Seed</c>). <c>Seed:Enabled</c> is true in appsettings.Development.json
/// and set by the Kubernetes overlay; it is off everywhere else.</summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public bool Enabled { get; set; }
}

/// <summary>
/// DEP-2, DEP-V2 (§9): when <c>Seed:Enabled</c>, after the migrations have been applied (skipped while any are pending),
/// idempotently creates the Admin <c>admin@aide.local</c> with a generated password, logged once at Warning (the
/// only secret ever logged, so the operator can sign in), and a demo project using the Fake LLM provider and Local Git,
/// on the stack <c>fe-react-vite</c> + <c>be-aspnet</c> + <c>data-efcore-postgres</c> + <c>vcs-github</c> (§9 0.4.0), owned by
/// that Admin and <b>released at <see cref="DemoReleasedVersion"/></b> (its Local repository tagged
/// <c>v0.1.0</c>), so "Start new version" (FR-60) can be tried at once. An existing account with the seed email is left untouched (its
/// password is never reset); other Admins don't matter. The demo project is created once per database: a
/// <see cref="EventTypes.DemoProjectSeeded"/> marker event records it, so deleting the demo doesn't bring it back.
/// <para>
/// §9 (0.2.0, migrated in 0.4.0): a second demo project, <see cref="DemoPresetProjectName"/>, seeded as the RetirePresets migration
/// converts a <see cref="DemoPresetId"/> project (FR-129, §4.23): <c>fe-nextjs</c> at <c>.</c> + <c>vcs-github</c>, with the
/// retired preset kept as history (the "retired, migrated" note). It starts in <b>planning</b>: its project request and
/// specification (with the composition's sections) are seeded locked, and the plan generation job is queued, so the Fake's
/// scripted specialist plan appears as a draft. Its own marker (<see cref="EventTypes.DemoPresetProjectSeeded"/>) means
/// databases seeded before it get it on the next start (and a database that had it is converted by the migration).
/// </para>
/// <para>
/// §9 (0.4.0): a third demo project, <see cref="DemoBaasProjectName"/>, on <c>fe-vue</c> + <c>data-supabase</c> (BaaS), starts in
/// <b>specification</b>: its project request is locked and the spec generation job is queued. Marker:
/// <see cref="EventTypes.DemoStackProjectSeeded"/>.
/// </para>
/// <para>
/// §9 (0.5.0): a fourth demo project, <see cref="DemoAnalysisProjectName"/>, infers its stack: it is in <b>analysis</b> with a
/// <c>stack_profile</c> draft holding one <c>unknown</c> layer, and a completed Fake tracker import (the version's
/// <c>source_items</c> v1). Marker: <see cref="EventTypes.DemoAnalysisProjectSeeded"/>.
/// </para>
/// <para>
/// §9 (0.4.0), only where deployments and databases are both Fake (<see cref="SeedFakeHostsAsync"/>): the released demo is
/// hosted (Netlify, Render, Render Postgres) and the BaaS demo gets its Fake Supabase database, each set up through the same
/// services as Settings → Deployment with the seed Admin's own Fake connections. With real providers they stay hostless.
/// </para>
/// <para>
/// DEP-V2: on a database seeded under 0.1.0, the demo project (still in refinement) is upgraded once to released 0.1.0 when
/// it is untouched (<see cref="UpgradeV1DemoAsync"/>), with its own marker (<see cref="EventTypes.DemoProjectReleaseUpgraded"/>).
/// </para>
/// </summary>
public sealed partial class DevSeeder(IServiceScopeFactory scopes, ILogger<DevSeeder> logger) : IHostedService
{
    public const string AdminEmail = "admin@aide.local";
    public const string AdminName = "Tevrin Admin";
    public const string DemoProjectName = "Demo: Todo API";
    public const int PasswordLength = 20;

    /// <summary>DEP-V2: the version the demo project is seeded as released at.</summary>
    public const string DemoReleasedVersion = "0.1.0";

    /// <summary>The <see cref="EventTypes.DemoProjectReleaseUpgraded"/> outcome when the 0.1.0 demo was moved to released 0.1.0.</summary>
    public const string UpgradeReleased = "released";

    /// <summary>The upgrade outcome when the demo project no longer exists.</summary>
    public const string UpgradeSkippedMissing = "skipped_missing";

    /// <summary>The upgrade outcome when the demo project was used or edited (or is already released).</summary>
    public const string UpgradeSkippedTouched = "skipped_touched";

    /// <summary>The reason recorded on the demo's seeded transition into release.</summary>
    public const string DemoReleasedReason = "Demo project seeded as released 0.1.0";

    /// <summary>§9: the second demo project, migrated from a retired preset, in planning.</summary>
    public const string DemoPresetProjectName = "Demo: Recipe Finder";

    /// <summary>§9, FR-129: the retired preset the second demo project was migrated from (kept as history).</summary>
    public const string DemoPresetId = "nextjs-frontend";

    /// <summary>The last shipped version of <see cref="DemoPresetId"/>.</summary>
    public const string DemoPresetVersion = "1.0.0";

    /// <summary>The reason recorded on the preset demo's seeded transition into planning.</summary>
    public const string DemoPresetReason = "Demo project seeded in planning, migrated from the retired nextjs-frontend preset";

    /// <summary>§9 (0.4.0): the third demo project, Vue with Supabase as a backend-as-a-service, in specification.</summary>
    public const string DemoBaasProjectName = "Demo: Vue Notes";

    /// <summary>The reason recorded on the BaaS demo's seeded transition into specification.</summary>
    public const string DemoBaasReason = "Demo project seeded in specification on fe-vue + data-supabase (BaaS)";

    /// <summary>§9 (0.5.0): the fourth demo project, inferring its stack, in analysis with a draft profile and a Fake tracker import.</summary>
    public const string DemoAnalysisProjectName = "Demo: Weather Board";

    public const string DemoAnalysisIdea =
        "A small weather dashboard: people save a few cities and see the current conditions and a five-day forecast for each, from a public weather API. Units switch between metric and imperial.";

    /// <summary>§9 (0.5.0): the Fake Jira items the analysis demo's import holds (an epic and four stories).</summary>
    public static IReadOnlyList<string> DemoImportKeys { get; } = ["FAKE-1", "FAKE-2", "FAKE-3", "FAKE-4", "FAKE-5"];

    public const string DemoBaasIdea =
        "A Vue single-page app for personal notes backed by Supabase: users sign in with email, create, edit, tag and delete their own notes, and search them. Row level security keeps every user's notes private.";

    public const string DemoPresetIdea =
        "A Next.js web app to search recipes from a public recipe API, view a recipe's ingredients and steps, and keep a list of favourites in the browser. There is no database of its own: the app calls the recipe API through backend-for-frontend route handlers, and tests use mocked API responses.";

    public const string DemoIdea =
        "A small REST API for a personal todo list. Users can create, list, update, complete and delete todos; each todo has a title, optional notes, an optional due date and a done flag. Lists can be filtered by done/not done and sorted by due date. Data is stored in a relational database, and the API is documented with OpenAPI.";

    // No look-alike characters (0/O, 1/l/I).
    private const string PasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (!scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<SeedOptions>>().Value.Enabled)
        {
            return;
        }

        try
        {
            await SeedAsync(scope.ServiceProvider, cancellationToken);
        }
        catch (Exception ex) when (ex is DbUpdateException or Npgsql.NpgsqlException or InvalidOperationException)
        {
            // A seed failure must not stop the API (the readiness check reports database problems).
            LogSeedFailed(logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Runs the seed once against the scope's database, in one transaction holding the account advisory lock (so
    /// concurrent replicas and registrations can't race it). Public for tests.
    /// </summary>
    public async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        var db = services.GetRequiredService<TevrinDbContext>();
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
        if (pending > 0)
        {
            LogPendingMigrations(logger, pending);
            return;
        }

        var accounts = services.GetRequiredService<AccountService>();
        string? newPassword = null;
        Guid? demoProjectId = null;
        Guid? presetProjectId = null;
        Guid? baasProjectId = null;
        Guid? analysisProjectId = null;
        Guid? upgradedProjectId = null;
        AppUser? admin;
        var usesFakeHosts = UsesFakeHosts(services);

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await accounts.LockAccountsAsync(cancellationToken);

            admin = await services.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(AdminEmail);
            if (admin is null)
            {
                (admin, newPassword) = await CreateAdminAsync(services, cancellationToken);
                if (admin is null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }
            }

            if (!await DemoAlreadySeededAsync(services, db, admin, cancellationToken))
            {
                demoProjectId = await CreateDemoProjectAsync(services, db, admin, usesFakeHosts, cancellationToken);
            }
            else if (!await db.Events.AnyAsync(e => e.Type == EventTypes.DemoProjectReleaseUpgraded, cancellationToken))
            {
                upgradedProjectId = await UpgradeV1DemoAsync(services, db, admin, cancellationToken);
            }

            if (!await db.Events.AnyAsync(e => e.Type == EventTypes.DemoPresetProjectSeeded, cancellationToken))
            {
                presetProjectId = await CreatePresetDemoProjectAsync(services, db, admin, cancellationToken);
            }

            if (!await db.Events.AnyAsync(e => e.Type == EventTypes.DemoStackProjectSeeded, cancellationToken))
            {
                baasProjectId = await CreateBaasDemoProjectAsync(services, db, admin, cancellationToken);
            }

            if (!await db.Events.AnyAsync(e => e.Type == EventTypes.DemoAnalysisProjectSeeded, cancellationToken))
            {
                analysisProjectId = await CreateAnalysisDemoProjectAsync(services, db, admin, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (newPassword is not null)
        {
            LogAdminSeeded(logger, AdminEmail, newPassword);
        }

        // §9: after the commit, as the setup services hold their own transaction and project lock.
        if (usesFakeHosts && admin is not null)
        {
            await SeedFakeHostsAsync(services, admin.Id, demoProjectId, baasProjectId, cancellationToken);
        }

        if (demoProjectId is { } projectId)
        {
            LogDemoProject(logger, projectId);
        }

        if (presetProjectId is { } presetProject)
        {
            LogDemoProject(logger, presetProject);
        }

        if (baasProjectId is { } baasProject)
        {
            LogDemoProject(logger, baasProject);
        }

        if (analysisProjectId is { } analysisProject)
        {
            LogDemoProject(logger, analysisProject);
        }

        if (upgradedProjectId is { } upgraded)
        {
            LogDemoUpgraded(logger, upgraded, DemoReleasedVersion);
        }
    }

    private static void AddMarker(IServiceProvider services, TevrinDbContext db, Guid projectId) =>
        db.AddEvent(
            EventTypes.DemoProjectSeeded,
            projectId: null,
            new { projectId },
            SystemActor.Name,
            services.GetRequiredService<TimeProvider>().GetUtcNow());

    /// <summary>Creates the seed Admin (inside the caller's transaction) with a generated password.</summary>
    private async Task<(AppUser? Admin, string? Password)> CreateAdminAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var password = GeneratePassword();
        var admin = new AppUser
        {
            Email = AdminEmail,
            UserName = AdminEmail,
            Name = AdminName,
            SystemRole = SystemRole.Admin,
            EmailConfirmed = true,
            CreatedAt = services.GetRequiredService<TimeProvider>().GetUtcNow(),
        };
        var result = await users.CreateAsync(admin, password);
        if (!result.Succeeded)
        {
            LogAdminFailed(logger, string.Join("; ", result.Errors.Select(e => e.Code)));
            return (null, null);
        }

        return (admin, password);
    }

    /// <summary>20 random characters with at least one letter and one digit (the password policy).</summary>
    public static string GeneratePassword()
    {
        while (true)
        {
            var password = RandomNumberGenerator.GetString(PasswordAlphabet, PasswordLength);
            if (password.Any(char.IsLetter) && password.Any(char.IsDigit))
            {
                return password;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Seeded admin {Email} with password {Password} (shown once; change it after signing in)")]
    private static partial void LogAdminSeeded(ILogger logger, string email, string password);

    [LoggerMessage(Level = LogLevel.Information, Message = "Upgraded the untouched 0.1.0 demo project {ProjectId} to released {Version}")]
    private static partial void LogDemoUpgraded(ILogger logger, Guid projectId, string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded demo project {ProjectId}")]
    private static partial void LogDemoProject(ILogger logger, Guid projectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dev seed skipped: {Count} pending migration(s); apply them and restart")]
    private static partial void LogPendingMigrations(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Dev seed could not create the admin account ({Errors})")]
    private static partial void LogAdminFailed(ILogger logger, string errors);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dev seed could not create the Local repository of demo project {ProjectId}; it is released without a tagged commit")]
    private static partial void LogDemoRepositoryFailed(ILogger logger, Exception exception, Guid projectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dev seed could not commit the skeleton of demo project {ProjectId}; it is in analysis with no code to analyse")]
    private static partial void LogAnalysisRepositoryFailed(ILogger logger, Exception exception, Guid projectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dev seed couldn't set up a Fake host for {Id}: {Code}")]
    private static partial void LogFakeHostRefused(ILogger logger, Guid id, string code);

    [LoggerMessage(Level = LogLevel.Error, Message = "Dev seed failed")]
    private static partial void LogSeedFailed(ILogger logger, Exception exception);
}

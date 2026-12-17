using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-484 (1.0.0): makes sure each official pack (<see cref="OfficialPackListings.All"/>) has its <c>packs</c> row
/// (<c>kind = official</c>, slug = its id, the M86 ids), its scope <c>pack:&lt;id&gt;</c> in OpenIddict's store and a
/// <c>public</c>, <c>listed</c> listing. Only what is missing is added, so running it again changes nothing and an admin's
/// unlist stays. One transaction under an advisory lock, so replicas starting together don't race.
/// </summary>
public static class OfficialPackSync
{
    /// <summary>The transaction-scoped advisory lock the sync takes.</summary>
    public const long LockKey = 0x7465_7672_0484;

    /// <summary>Returns how many rows, scopes and listings it added (0 when everything existed).</summary>
    public static async Task<int> RunAsync(TevrinDbContext db, IOpenIddictScopeManager scopes, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(scopes);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})", cancellationToken);
        var added = 0;
        foreach (var pack in OfficialPackListings.All)
        {
            added += await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO packs (id, kind, slug, title, project_id, created_by, created_at)
                VALUES ({pack.PackId}, 'official', {pack.Slug}, {pack.Title}, NULL, NULL, {now})
                ON CONFLICT DO NOTHING
                """,
                cancellationToken);
            added += await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO pack_listings (pack_id, visibility, status, summary, description, tags, updated_at)
                SELECT id, 'public', 'listed', {pack.Summary}, '', CAST({TevrinJson.Serialize(pack.Tags)} AS jsonb), {now}
                FROM packs WHERE kind = 'official' AND slug = {pack.Slug}
                ON CONFLICT (pack_id) DO NOTHING
                """,
                cancellationToken);

            var scope = ScopeRequestRules.PackScope(pack.Slug);
            if (await scopes.FindByNameAsync(scope, cancellationToken) is null)
            {
                await scopes.CreateAsync(new OpenIddictScopeDescriptor { Name = scope, DisplayName = pack.Title }, cancellationToken);
                added++;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return added;
    }
}

/// <summary>
/// FR-484: runs <see cref="OfficialPackSync"/> at start-up in <c>api</c>, after migrations (skipped while any is pending).
/// Failures are logged and never stop the API; the next start tries again.
/// </summary>
public sealed partial class OfficialPackSyncService(IServiceScopeFactory scopes, TimeProvider time, ILogger<OfficialPackSyncService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
            {
                return;
            }

            var added = await OfficialPackSync.RunAsync(db, scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>(), time.GetUtcNow(), cancellationToken);
            if (added > 0)
            {
                LogSynced(logger, added);
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or Npgsql.NpgsqlException or InvalidOperationException)
        {
            LogFailed(logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "FR-484: added {Count} official pack row(s), listing(s) or scope(s)")]
    private static partial void LogSynced(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The official pack sync failed; it runs again on the next start")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>FR-479–FR-481, FR-484 (1.0.0): the publishing services of the API host.</summary>
public static class PackPublishingServices
{
    /// <summary>Publishing, listings, the run-start version check, the access revocation (M102) and the
    /// official pack sync. Needs OpenIddict's core managers (<c>AddTevrinDeveloperApps</c>).</summary>
    public static IServiceCollection AddTevrinPackPublishing(this IServiceCollection services)
    {
        services.AddScoped<PackPublisher>();
        services.AddScoped<PackListings>();
        services.AddScoped<PackVersionResolver>();
        services.AddScoped<IPackAccessRevocation, Access.PackAccessRevocation>();
        services.AddHostedService<OfficialPackSyncService>();
        return services;
    }

    /// <summary>FR-482, FR-483, FR-485 (M101): invite lists, email verification, the marketplace and their email jobs.
    /// Needs the job queue and the notification options (<c>App</c>, <c>Smtp</c>) of the API host.</summary>
    public static IServiceCollection AddTevrinMarketplace(this IServiceCollection services)
    {
        services.AddOptions<EmailVerificationOptions>()
            .BindConfiguration(EmailVerificationOptions.SectionName)
            .Validate(o => o.MaxPerDay is >= 1 and <= 100, "Auth:EmailVerification:MaxPerDay must be 1–100.")
            .ValidateOnStart();
        services.AddScoped<PackInvites>();
        services.AddScoped<Marketplace>();
        services.AddScoped<Accounts.EmailVerification>();
        services.AddJobHandler<EmailVerificationJobHandler>(PlatformJobTypes.EmailVerification);
        services.AddJobHandler<PackInviteNoticeJobHandler>(PlatformJobTypes.PackInviteNotice);
        services.AddJobHandler<PasswordChangedNoticeJobHandler>(PlatformJobTypes.PasswordChangedNotice); // FR-588: queued by auth
        return services;
    }
}

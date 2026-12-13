using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using Tevrin.Auth.Configuration;
using Tevrin.Infrastructure.Persistence;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.Auth.Server;

/// <summary>What <see cref="WebClientSync.SyncAsync"/> did.</summary>
public enum WebClientSyncResult
{
    Created,
    Updated,
    Unchanged,

    /// <summary>No secret is configured (Development and Testing only): the client isn't synced.</summary>
    NotConfigured,

    /// <summary>A developer app holds the client id (only possible if it was configured to an app's id): left alone.</summary>
    Refused,
}

/// <summary>
/// FR-531 (1.0.0): at start-up, under an advisory lock (several replicas may start at once), creates or updates the one
/// OpenIddict application of Tevrin web from <c>Auth:WebClient</c>: confidential, consent type <c>implicit</c> (first
/// party, no consent screen), permission for the authorization, end-session and token endpoints, the code grant,
/// <c>response_type=code</c> and the <c>openid email profile</c> scopes, PKCE required, and the configured redirect and
/// post-logout URIs (matched exactly). Idempotent: an application that already matches, secret included, isn't written.
/// When the database can't be reached yet the first try is logged and retried every <see cref="RetryInterval"/>.
/// </summary>
public sealed partial class WebClientSync(
    IServiceScopeFactory scopes, IOptions<AuthServerOptions> options, TimeProvider time, ILogger<WebClientSync> logger) : IHostedService, IDisposable
{
    /// <summary>Transaction-scoped advisory lock of the sync ("TEVR" 0002).</summary>
    public const long LockKey = 0x54_45_56_52_00_02;

    public const string DisplayName = "Tevrin web";

    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _stopping = new();
    private Task? _retry;
    private bool _disposed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SyncAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or InvalidOperationException or TimeoutException)
        {
            LogSyncFailed(logger, ex);
            _retry = RetryAsync(_stopping.Token);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // The host may dispose the service before stopping it (a test factory torn down early): nothing left to stop.
        if (_disposed)
        {
            return;
        }

        await _stopping.CancelAsync();
        if (_retry is not null)
        {
            await Task.WhenAny(_retry, Task.Delay(Timeout.Infinite, cancellationToken));
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _stopping.Dispose();
    }

    /// <summary>One sync, in its own transaction holding <see cref="LockKey"/>.</summary>
    public async Task<WebClientSyncResult> SyncAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value.WebClient;
        if (string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            LogNotConfigured(logger, AuthConfigurationRules.WebClientSecretKey);
            return WebClientSyncResult.NotConfigured;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})", cancellationToken);

        if (await db.DeveloperApps.AnyAsync(a => a.ClientId == settings.ClientId, cancellationToken))
        {
            LogRefused(logger, settings.ClientId);
            return WebClientSyncResult.Refused;
        }

        var desired = Descriptor(settings);
        var result = WebClientSyncResult.Unchanged;
        if (await applications.FindByClientIdAsync(settings.ClientId, cancellationToken) is not { } existing)
        {
            await applications.CreateAsync(desired, cancellationToken);
            result = WebClientSyncResult.Created;
        }
        else if (!await MatchesAsync(applications, existing, desired, cancellationToken))
        {
            await applications.PopulateAsync(existing, desired, cancellationToken);
            await applications.UpdateAsync(existing, settings.ClientSecret, cancellationToken);
            result = WebClientSyncResult.Updated;
        }

        await transaction.CommitAsync(cancellationToken);
        LogSynced(logger, settings.ClientId, result);
        return result;
    }

    /// <summary>The web client as configured (FR-531).</summary>
    public static OpenIddictApplicationDescriptor Descriptor(WebClientSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = settings.ClientId,
            ClientSecret = settings.ClientSecret,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = DisplayName,
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.EndSession,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + Scopes.OpenId,
                Permissions.Scopes.Email,
                Permissions.Scopes.Profile,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var uri in settings.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(uri, UriKind.Absolute));
        }

        foreach (var uri in settings.PostLogoutRedirectUris)
        {
            descriptor.PostLogoutRedirectUris.Add(new Uri(uri, UriKind.Absolute));
        }

        return descriptor;
    }

    private static async Task<bool> MatchesAsync(IOpenIddictApplicationManager applications, object existing, OpenIddictApplicationDescriptor desired, CancellationToken cancellationToken)
    {
        var current = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(current, existing, cancellationToken);
        return current.ClientType == desired.ClientType
            && current.ConsentType == desired.ConsentType
            && current.DisplayName == desired.DisplayName
            && current.RedirectUris.SetEquals(desired.RedirectUris)
            && current.PostLogoutRedirectUris.SetEquals(desired.PostLogoutRedirectUris)
            && current.Permissions.SetEquals(desired.Permissions)
            && current.Requirements.SetEquals(desired.Requirements)
            && await applications.ValidateClientSecretAsync(existing, desired.ClientSecret!, cancellationToken);
    }

    private async Task RetryAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RetryInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await SyncAsync(stoppingToken);
                return;
            }
            catch (Exception ex) when (ex is DbException or DbUpdateException or InvalidOperationException or TimeoutException)
            {
                LogSyncFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Web client {ClientId} synced: {Result}")]
    private static partial void LogSynced(ILogger logger, string clientId, WebClientSyncResult result);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The web client isn't synced: {Setting} is not set (Development and Testing only)")]
    private static partial void LogNotConfigured(ILogger logger, string setting);

    [LoggerMessage(Level = LogLevel.Error, Message = "The web client {ClientId} isn't synced: a developer app holds that client id")]
    private static partial void LogRefused(ILogger logger, string clientId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The web client sync failed; it is retried every 30 seconds")]
    private static partial void LogSyncFailed(ILogger logger, Exception exception);
}

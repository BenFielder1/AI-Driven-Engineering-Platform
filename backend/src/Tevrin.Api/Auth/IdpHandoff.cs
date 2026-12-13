using Tevrin.Api.Features.Git;
using Tevrin.Api.Features.GitLab;
using Tevrin.Domain.GitHub;
using Tevrin.Infrastructure.Bitbucket;
using Tevrin.Infrastructure.GitHub;
using Tevrin.Infrastructure.GitLab;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Api.Auth;

/// <summary>
/// FR-537, §4.125, D-1.0.0-74 (1.0.0, M109): how a Git-host sign-in started from <c>auth</c>'s Sign in page (with
/// <c>idpBinding</c>) is handed back to <c>auth</c>: a ticket in <c>sign_in_tickets</c> and a redirect to
/// <c>{Auth:Issuer}account/external?ticket=…</c>. The ticket and binding are never logged.
/// </summary>
public sealed class IdpHandoff(SignInTicketStore tickets, WebSignInSettings settings)
{
    /// <summary>A <c>sign_in</c> ticket for <paramref name="userId"/>; where to send the browser.</summary>
    public async Task<string> SignInAsync(Guid userId, string idp, string bindingHash, string? returnUrl, CancellationToken cancellationToken)
    {
        var ticket = await tickets.CreateAsync(SignInTicketPurposes.SignIn, userId, idp, providerKey: null, bindingHash, returnUrl, cancellationToken);
        return WebSignInUrls.AccountExternal(settings.Issuer, ticket);
    }

    /// <summary>A <c>link</c> ticket: the Git-host email matched <paramref name="userId"/>'s unlinked account; where to send
    /// the browser (the Link page on <c>auth</c>).</summary>
    public async Task<string> LinkAsync(Guid userId, string idp, string providerKey, string bindingHash, string? returnUrl, CancellationToken cancellationToken)
    {
        var ticket = await tickets.CreateAsync(SignInTicketPurposes.Link, userId, idp, providerKey, bindingHash, returnUrl, cancellationToken);
        return WebSignInUrls.AccountExternal(settings.Issuer, ticket);
    }

    /// <summary>FR-538: a sign-in start with no <c>idpBinding</c> and no session goes through <c>auth</c>.</summary>
    public static string SignInRedirect(string? returnUrl) => WebSignInRules.SignInUrl(ReturnUrls.Sanitize(returnUrl));

    /// <summary>The <c>idpBinding</c> a start route accepts (SHA-256 hex of the binding cookie), else <see langword="null"/>.</summary>
    public static string? Binding(string? idpBinding) => SignInTicketRules.IsBindingHash(idpBinding) ? idpBinding : null;
}

/// <summary>A GitHub sign-in whose email matches an existing, unlinked account (FR-537, §4.125 <c>link</c>), held for link
/// completion with the App's user tokens (none for the 0.1.0 OAuth App).</summary>
public sealed record GitHubPendingLink(
    Guid Id, Guid OfferedToUserId, string GithubId, string Login, string? AvatarUrl, GitHubUserTokens? Tokens, DateTimeOffset ExpiresAt)
    : IGitPendingLink
{
    public override string ToString() => $"GitHubPendingLink {{ Id = {Id}, Login = {Login} }}";
}

/// <summary>FR-537: GitHub's pending email links (<see cref="GitPendingLinkStore{TLink}"/>), cookie on <c>/api/auth/github</c>.</summary>
public sealed class GitHubPendingLinks(Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dataProtection, TimeProvider time)
    : GitPendingLinkStore<GitHubPendingLink>(dataProtection, time, Purpose)
{
    public const string CookieName = "tevrin.github.link";

    public const string CookiePath = "/api/auth/github";

    private const string Purpose = "Tevrin.GitHub.PendingLink.v1";

    public (string CookieValue, GitHubPendingLink Link) Add(Guid offeredTo, string githubId, string login, string? avatarUrl, GitHubUserTokens? tokens)
    {
        var link = new GitHubPendingLink(Guid.CreateVersion7(), offeredTo, githubId, login, avatarUrl, tokens, Time.GetUtcNow() + GitOAuthLimits.Lifetime);
        return (AddCore(link), link);
    }
}

/// <summary>
/// FR-532, FR-537 (1.0.0, M109): writes <c>sign_in_providers</c>, the "Continue with …" buttons <c>auth</c> shows: GitHub
/// when sign-in is configured (App or OAuth App), each enabled GitLab instance with an OAuth application, and Bitbucket
/// when its consumer is configured. Run at start-up and after an admin changes a Git host's sign-in settings. No secrets.
/// </summary>
public sealed partial class SignInProviderSync(
    SignInProviderStore store,
    GitHubSignInResolver github,
    IGitLabInstances gitlab,
    IBitbucketConsumer bitbucket,
    ILogger<SignInProviderSync> logger)
{
    public async Task<IReadOnlyList<SignInProviderEntry>> EntriesAsync(CancellationToken cancellationToken)
    {
        var entries = new List<SignInProviderEntry>();
        if (await github.ModeAsync(cancellationToken) != GitHubSignInMode.None)
        {
            entries.Add(new(SignInTicketRules.GitHubIdp, "GitHub", "/api/auth/github"));
        }

        foreach (var instance in GitLabEndpoints.SignInInstances(await gitlab.ListAsync(cancellationToken)))
        {
            entries.Add(new(SignInTicketRules.GitLabIdp(instance.Id), instance.Name, $"/api/auth/gitlab/start?instanceId={instance.Id:D}&mode=signin"));
        }

        if ((await bitbucket.GetAsync(cancellationToken)).OAuthConfigured)
        {
            entries.Add(new(SignInTicketRules.BitbucketIdp, "Bitbucket", "/api/auth/bitbucket/start?mode=signin"));
        }

        return entries;
    }

    public async Task SyncAsync(CancellationToken cancellationToken)
    {
        var entries = await EntriesAsync(cancellationToken);
        if (await store.ReplaceAsync(entries, cancellationToken))
        {
            LogSynced(logger, entries.Count);
        }
    }

    /// <summary>Runs <see cref="SyncAsync"/> and logs (never throws) a failure: the buttons catch up at the next change.</summary>
    public async Task TrySyncAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SyncAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSyncFailed(logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sign-in providers updated ({Count} enabled)")]
    private static partial void LogSynced(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Updating the sign-in providers failed ({FailureType})")]
    private static partial void LogSyncFailed(ILogger logger, string failureType);
}

/// <summary>FR-532: syncs <c>sign_in_providers</c> once at start-up, when the schema is up to date (only <c>api</c> migrates,
/// before it starts in deployed environments).</summary>
public sealed partial class SignInProviderStartupSync(IServiceScopeFactory scopes, ILogger<SignInProviderStartupSync> logger) : BackgroundService
{
    /// <summary>Runs in the background so start-up never waits on (or fails with) the database; skipped while the build
    /// writes the contract.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (WebSignInRules.IsBuildTimeGeneration)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.TevrinDbContext>();
            if ((await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetPendingMigrationsAsync(db.Database, stoppingToken)).Any())
            {
                LogSkipped(logger);
                return;
            }

            await scope.ServiceProvider.GetRequiredService<SignInProviderSync>().TrySyncAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSkipped(logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sign-in providers not synced at start-up: the database isn't ready")]
    private static partial void LogSkipped(ILogger logger);
}

/// <summary>FR-532: after an admin endpoint that may change a Git host's sign-in settings, re-sync the providers.</summary>
public sealed class SignInProviderSyncFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var result = await next(context);
        await context.HttpContext.RequestServices.GetRequiredService<SignInProviderSync>().TrySyncAsync(context.HttpContext.RequestAborted);
        return result;
    }
}

public static class IdpHandoffServiceCollectionExtensions
{
    public static IServiceCollection AddIdpHandoff(this IServiceCollection services)
    {
        services.AddTevrinSignInTickets();
        services.AddScoped<IdpHandoff>();
        services.AddSingleton<GitHubPendingLinks>();
        services.AddScoped<SignInProviderSync>();
        services.AddHostedService<SignInProviderStartupSync>();
        return services;
    }
}

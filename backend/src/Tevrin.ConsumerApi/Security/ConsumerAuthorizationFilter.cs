using System.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Net.Http.Headers;
using Tevrin.ConsumerApi.Errors;
using Tevrin.Platform.Access;
using Tevrin.Platform.Consumer;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.ConsumerApi.Security;

/// <summary>
/// FR-490 (part b): which pack a run belongs to, for §4.111 check 3. The slug of the run's pack when the run is in one of
/// the app's workspaces; <c>null</c> otherwise (404, whether the run exists or not).
/// </summary>
public interface IConsumerRunLocator
{
    Task<string?> FindPackSlugAsync(Guid appId, Guid runId, CancellationToken cancellationToken);
}

/// <summary>Until app runs exist (M103 part b), no run is in any app's workspace.</summary>
public sealed class NoConsumerRuns : IConsumerRunLocator
{
    public Task<string?> FindPackSlugAsync(Guid appId, Guid runId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}

/// <summary>
/// FR-490, FR-495, §4.111 (1.0.0, M103): the one authorisation of every <c>/v1</c> route. It gathers the facts —
/// the token (validated by OpenIddict Validation, <see cref="ConsumerTokenValidation"/>), the app behind its client id,
/// for run routes (<c>{runId}</c>) the run's pack (<see cref="IConsumerRunLocator"/>), and for routes naming a pack
/// (<c>{slug}</c>, or the run's) the grant and listing (<see cref="IAppAccessReader"/>) — and lets the pure
/// <see cref="ConsumerAuthorization.Decide"/> answer. A refusal is ProblemDetails with RFC 6750's
/// <c>WWW-Authenticate</c>; an allowed request carries its <see cref="ConsumerCaller"/>, and its spans and logs are tagged
/// with the app and pack.
/// </summary>
public sealed partial class ConsumerAuthorizationFilter(
    ConsumerApps apps, IAppAccessReader access, IConsumerRunLocator runs, ILogger<ConsumerAuthorizationFilter> logger) : IEndpointFilter
{
    public const string SlugRouteValue = "slug";
    public const string RunIdRouteValue = "runId";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var cancellationToken = http.RequestAborted;

        var token = await ReadTokenStateAsync(http);
        var clientId = token == ConsumerTokenState.Valid ? ConsumerCallers.ClientId(http.User) : null;
        var app = clientId is null ? null : await apps.FindByClientIdAsync(clientId, cancellationToken);
        var facts = new ConsumerRequestFacts(token == ConsumerTokenState.Valid && clientId is null ? ConsumerTokenState.Invalid : token, app?.State ?? ConsumerAppState.Missing);

        Guid? packId = null;
        if (facts.Token == ConsumerTokenState.Valid && app is { State: ConsumerAppState.Enabled })
        {
            var slug = http.GetRouteValue(SlugRouteValue) as string;
            if (http.GetRouteValue(RunIdRouteValue) is { } runValue)
            {
                slug = Guid.TryParse(runValue as string, out var runId) ? await runs.FindPackSlugAsync(app.Id, runId, cancellationToken) : null;
                facts = facts with { RunInAppWorkspace = slug is not null };
            }

            if (slug is not null)
            {
                var status = await access.GetAsync(app.Id, slug, cancellationToken);
                packId = status.PackId;
                // The stored slug, not the route's: packs.slug is citext, and the scope is pack:<stored slug>.
                facts = facts with
                {
                    Slug = status.Slug ?? slug,
                    TokenScopes = ConsumerCallers.Scopes(http.User),
                    Grant = status.Status.State,
                    PackWithdrawn = status.Status.PackWithdrawn,
                    OwnerSeesListing = status.Status.OwnerSeesListing,
                };
            }
        }

        var decision = ConsumerAuthorization.Decide(facts);
        if (!decision.IsAllowed)
        {
            LogRefused(logger, decision.Status, decision.ErrorCode ?? string.Empty);
            return ConsumerProblems.Refusal(decision);
        }

        var caller = new ConsumerCaller(app!, packId, facts.Slug);
        http.SetCaller(caller);
        Activity.Current?.SetTag(ConsumerTelemetry.AppTag, caller.App.Id);
        if (caller.Slug is not null)
        {
            Activity.Current?.SetTag(ConsumerTelemetry.PackTag, caller.Slug);
        }

        using (logger.BeginScope(new Dictionary<string, object?> { [ConsumerTelemetry.AppTag] = caller.App.Id, [ConsumerTelemetry.PackTag] = caller.Slug }))
        {
            return await next(context);
        }
    }

    /// <summary>§4.111 check 1: a token OpenIddict Validation's scheme accepts is <see cref="ConsumerTokenState.Valid"/>
    /// (asked of the scheme itself: the identity's <c>AuthenticationType</c> is the token handler's, not the scheme name);
    /// no <c>Authorization: Bearer</c> header is <see cref="ConsumerTokenState.Missing"/>; one it didn't accept (bad
    /// signature, expired, another issuer or audience, a PAT) is <see cref="ConsumerTokenState.Invalid"/>.</summary>
    public static async Task<ConsumerTokenState> ReadTokenStateAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var result = await http.AuthenticateAsync(ConsumerTokenValidation.Scheme);
        if (result.Succeeded && result.Principal.Identity is { IsAuthenticated: true })
        {
            http.User = result.Principal;
            return ConsumerTokenState.Valid;
        }

        var authorization = http.Request.Headers[HeaderNames.Authorization].ToString();
        return authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && authorization.Length > "Bearer ".Length
            ? ConsumerTokenState.Invalid
            : ConsumerTokenState.Missing;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Consumer API request refused: {Status} {ErrorCode}")]
    private static partial void LogRefused(ILogger logger, int status, string errorCode);
}

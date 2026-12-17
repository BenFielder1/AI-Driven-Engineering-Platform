using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Accounts;
using Tevrin.Domain.Common;
using Tevrin.Domain.GitHub;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Api.Features.Auth;

/// <summary>
/// FR-1 (sign out, me), FR-2 (GitHub), antiforgery token and provider discovery (§6 auth rows). FR-535–FR-538 (1.0.0,
/// M109): signing in goes through the auth host (<c>GET /api/auth/signin</c> and its OpenID Connect callback); the
/// password endpoints <c>POST /api/auth/login</c> and <c>/register</c> are removed (D-1.0.0-72); sign-out answers the
/// auth host's end-session URL; a Git-host link confirmed on the auth host completes at
/// <c>/api/auth/{host}/link/complete</c>.
/// </summary>
public static partial class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapGet("/signin", StartWebSignIn)
            .WithName("StartWebSignIn")
            .WithSummary("FR-535: redirects to the auth host's authorize endpoint (authorization code with PKCE S256, client tevrin-web, " +
                "scopes openid email profile, redirect URI {App:PublicBaseUrl}/api/auth/oidc/callback). returnUrl is a same-origin path " +
                "(not /login, /register or /api…; otherwise /home); prompt=create opens the auth host's Create an account page. " +
                "Redirects to /login?error=SIGN_IN_FAILED when the auth host can't be reached.")
            .AllowAnonymous()
            .Produces(StatusCodes.Status302Found);

        group.MapGet("/oidc/callback", WebSignInCallback)
            .WithName("WebSignInCallback")
            .WithSummary("FR-535: the auth host's redirect, handled by the OpenID Connect handler: checks the state, exchanges the code " +
                "with the PKCE verifier and the client secret, checks the identity token (issuer, audience, signature, nonce, lifetime), " +
                "finds the user by sub (refusing a missing or locked-out one), sets the auth cookie and XSRF-TOKEN, and redirects to the " +
                "returnUrl. Any failure redirects to /login?error=SIGN_IN_FAILED.")
            .AllowAnonymous()
            .Produces(StatusCodes.Status302Found);

        group.MapPost("/logout", Logout)
            .WithName("Logout")
            .WithSummary("FR-536: sign out (clears the auth cookie) and return the auth host's end-session URL, which the web app " +
                "navigates to so the auth host's session ends too. Requires X-XSRF-TOKEN when signed in.")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{host:regex(^(github|gitlab|bitbucket)$)}/link/complete", CompleteGitHostLink)
            .WithName("CompleteGitHostLink")
            .WithSummary("FR-537, §4.125: after the account's owner gave their password on the auth host's Link page, saves the Git-host " +
                "connection held in this browser's pending link cookie, for a confirmed, unexpired link ticket of the same user, and " +
                "redirects to the ticket's interrupted authorization request on the auth host (or /api/auth/signin when it kept none), so the " +
                "sign-in finishes on the page it started from. Otherwise redirects to /login?error=SIGN_IN_FAILED.")
            .AllowAnonymous()
            .Produces(StatusCodes.Status302Found);

        group.MapGet("/me", GetCurrentUser)
            .WithName("GetCurrentUser")
            .WithSummary("The signed-in user with their system role. FR-587–FR-589: email verification, commit credit, whether a password is set, and the uploaded picture's URL (null: initials).")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPatch("/me", UpdateCurrentUser)
            .WithName("UpdateCurrentUser")
            .WithSummary("FR-177, FR-587: change the signed-in user's own profile: name (trimmed, 1–80 characters, no control characters) and/or commitCreditOptOut (\"Credit me on commits made by Tevrin\"). At least one is required; 400 VALIDATION otherwise. The email can't be changed. Browser session only.")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/providers", GetProviders)
            .WithName("GetAuthProviders")
            .WithSummary("Which sign-in providers are configured, how GitHub sign-in works (githubMode: app, oauth or none; D-V2-7), the GitLab instances offering \"Continue with GitLab\" (FR-131), whether verification emails can be sent (emailVerification, FR-483), and the auth host's Change password page (passwordUrl, FR-588).")
            .AllowAnonymous();

        group.MapGet("/antiforgery", GetAntiforgeryToken)
            .WithName("GetAntiforgeryToken")
            .WithSummary("Issues the XSRF-TOKEN cookie; send its value as X-XSRF-TOKEN on cookie-authenticated mutations.")
            .AllowAnonymous();

        group.MapGet("/github", StartGitHubSignIn)
            .WithName("StartGitHubSignIn")
            .WithSummary("Redirects to GitHub to sign in (FR-2). Once a Tevrin GitHub App exists this uses its user authorization flow with PKCE, which also connects GitHub (FR-80, FR-81, D-V2-7). " +
                "FR-537: from the auth host's Sign in page, idpBinding (SHA-256 hex of its binding cookie) and returnUrl (its authorize request) are given, and the flow ends with a sign-in ticket at {Auth:Issuer}account/external. " +
                "FR-538: without idpBinding, a signed-in browser links GitHub as before, and a signed-out one is redirected to /api/auth/signin. 404 when GitHub sign-in isn't configured.")
            .AllowAnonymous()
            .Produces(StatusCodes.Status302Found)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/github/link", StartGitHubLink)
            .WithName("StartGitHubLink")
            .WithSummary("Redirects to GitHub to link it to the signed-in account (FR-2). 404 when not configured.")
            .RequireAuthorization()
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/github/callback", GitHubCallback)
            .WithName("GitHubCallback")
            .WithSummary("GitHub OAuth callback, handled by the GitHub handler: redirects to returnUrl, or to " +
                "/login?error=GITHUB_AUTH_FAILED&reason=… on failure. 404 when GitHub sign-in isn't configured.")
            .AllowAnonymous()
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static Task<IResult> StartWebSignIn(
        HttpContext http, [MaxLength(SignInTicketRules.MaxReturnUrlLength)] string? returnUrl, [MaxLength(20)] string? prompt) =>
        WebSignIn.ChallengeAsync(http, returnUrl, prompt);

    /// <summary>Only reached when the OpenID Connect handler didn't answer the callback (it always does).</summary>
    private static RedirectHttpResult WebSignInCallback() => TypedResults.Redirect(WebSignInRules.FailureUrl);

    private static async Task<Ok<LogoutResponse>> Logout(
        AccountService accounts, WebSignInSettings web, IOptions<AppOptions> app, HttpContext httpContext)
    {
        await accounts.SignOutAsync(httpContext);
        return TypedResults.Ok(new LogoutResponse(
            WebSignInUrls.EndSession(web.Issuer, web.ClientId, WebSignInUrls.WebHome(app.Value.PublicBaseUrl))));
    }

    /// <summary>FR-537, §4.125 link completion: the host's sign-in saves its pending connection, or the failure page.</summary>
    private static async Task<RedirectHttpResult> CompleteGitHostLink(
        string host,
        [MaxLength(64)] string? ticket,
        HttpContext http,
        SignInTicketStore tickets,
        WebSignInSettings web,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var stored = await tickets.FindAsync(ticket, cancellationToken);
        var services = http.RequestServices;
        var completed = stored is not null && SignInTicketRules.HostOf(stored.Idp) == host && host switch
        {
            "github" => await services.GetRequiredService<GitHubSignIn>().CompleteIdpLinkAsync(http, stored, cancellationToken),
            "gitlab" => await services.GetRequiredService<GitLab.GitLabSignIn>().CompleteIdpLinkAsync(http, stored, cancellationToken),
            "bitbucket" => await services.GetRequiredService<Bitbucket.BitbucketSignIn>().CompleteIdpLinkAsync(http, stored, cancellationToken),
            _ => false,
        };
        if (!completed)
        {
            LogLinkNotCompleted(loggers.CreateLogger(typeof(AuthEndpoints)), host);
            return TypedResults.Redirect(WebSignInRules.FailureUrl);
        }

        // The ticket keeps the interrupted authorization request; the auth host now has a session, so it answers with a code
        // and the callback restores the page the person started from (its return URL is in the request's state).
        return TypedResults.Redirect(WebSignInUrls.AuthorizeContinuation(web.Issuer, stored!.ReturnUrl) ?? IdpHandoff.SignInRedirect(null));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A {Host} link completion was refused")]
    private static partial void LogLinkNotCompleted(ILogger logger, string host);

    private static async Task<Results<Ok<UserDto>, ProblemHttpResult>> GetCurrentUser(
        ClaimsPrincipal principal, TevrinDbContext db, Infrastructure.Accounts.IAvatarStore avatars, CancellationToken cancellationToken)
    {
        var userId = principal.GetUserId();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        return user is null
            ? ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.")
            : TypedResults.Ok(UserDto.From(user, await avatars.FindHashAsync(user.Id, cancellationToken)));
    }

    private static async Task<Results<Ok<UserDto>, ValidationProblem, ProblemHttpResult>> UpdateCurrentUser(
        UpdateCurrentUserRequest request,
        ClaimsPrincipal principal,
        TevrinDbContext db,
        Infrastructure.Accounts.IAvatarStore avatars,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CommitCreditOptOut is null && request.Name is null)
        {
            return ApiProblems.Validation(new DomainError(ErrorCodes.Validation, "Give a name or say whether to credit you on commits.")
            {
                Details = ["name: Give name or commitCreditOptOut.", "commitCreditOptOut: Give name or commitCreditOptOut."],
            });
        }

        string? name = null;
        if (request.Name is not null)
        {
            var checkedName = ProfileRules.DisplayName(request.Name);
            if (checkedName.IsFailure)
            {
                return ApiProblems.Validation(checkedName.Error!);
            }

            name = checkedName.Value;
        }

        var userId = principal.GetUserId();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.");
        }

        if (request.CommitCreditOptOut is { } optOut)
        {
            user.CommitCreditOptOut = optOut;
        }

        if (name is not null)
        {
            user.Name = name;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(UserDto.From(user, await avatars.FindHashAsync(user.Id, cancellationToken)));
    }

    private static async Task<Ok<AuthProvidersDto>> GetProviders(
        WebSignInSettings web,
        Platform.Accounts.EmailVerification verification,
        GitHubSignInResolver github,
        Infrastructure.GitLab.IGitLabInstances gitlab,
        Infrastructure.Bitbucket.IBitbucketConsumer bitbucket,
        CancellationToken cancellationToken)
    {
        var mode = await github.ModeAsync(cancellationToken);
        var gitlabInstances = GitLab.GitLabEndpoints.SignInInstances(await gitlab.ListAsync(cancellationToken));
        var bitbucketConsumer = await bitbucket.GetAsync(cancellationToken);
        return TypedResults.Ok(new AuthProvidersDto(mode != GitHubSignInMode.None, mode, gitlabInstances, bitbucketConsumer.OAuthConfigured)
        {
            EmailVerification = verification.CanSendLinks,
            PasswordUrl = WebSignInUrls.AccountPassword(web.Issuer),
        });
    }

    private static NoContent GetAntiforgeryToken(HttpContext httpContext)
    {
        AntiforgeryProtection.IssueTokens(httpContext);
        return TypedResults.NoContent();
    }

    private static async Task<Results<ChallengeHttpResult, RedirectHttpResult, ValidationProblem, ProblemHttpResult>> StartGitHubSignIn(
        [MaxLength(SignInTicketRules.MaxReturnUrlLength)] string? returnUrl,
        [MaxLength(64)] string? idpBinding,
        ClaimsPrincipal principal,
        GitHubSignInResolver github,
        CancellationToken cancellationToken)
    {
        if (await github.ModeAsync(cancellationToken) == GitHubSignInMode.None)
        {
            return GitHubNotConfigured();
        }

        if (idpBinding is not null)
        {
            // FR-537: from the auth host's Sign in page; the flow ends with a ticket for the auth host.
            if (IdpHandoff.Binding(idpBinding) is not { } binding)
            {
                return ApiProblems.Validation(new DomainError(ErrorCodes.Validation, "The request is invalid.") { Details = ["idpBinding: Start from the sign-in page."] });
            }

            var handoff = new AuthenticationProperties { RedirectUri = ReturnUrls.Default };
            handoff.Items[GitHubAuth.ModeItem] = GitHubAuth.IdpMode;
            handoff.Items[GitHubAuth.IdpBindingItem] = binding;
            handoff.Items[GitHubAuth.IdpReturnItem] = SignInTicketRules.IsReturnUrl(returnUrl) ? returnUrl : string.Empty;
            return TypedResults.Challenge(handoff, [AuthConstants.GitHubScheme]);
        }

        if (principal.GetUserId() is null)
        {
            // FR-538: signing in starts on the auth host.
            return TypedResults.Redirect(IdpHandoff.SignInRedirect(returnUrl));
        }

        return TypedResults.Challenge(
            new AuthenticationProperties { RedirectUri = ReturnUrls.Sanitize(returnUrl) },
            [AuthConstants.GitHubScheme]);
    }

    private static async Task<Results<ChallengeHttpResult, ProblemHttpResult>> StartGitHubLink(
        string? returnUrl, GitHubSignInResolver github, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (await github.ModeAsync(cancellationToken) == GitHubSignInMode.None)
        {
            return GitHubNotConfigured();
        }

        var properties = new AuthenticationProperties { RedirectUri = ReturnUrls.Sanitize(returnUrl) };
        properties.Items[GitHubAuth.ModeItem] = GitHubAuth.LinkMode;
        properties.Items[GitHubAuth.LinkUserItem] = principal.GetUserId()?.ToString();
        return TypedResults.Challenge(properties, [AuthConstants.GitHubScheme]);
    }

    /// <summary>Only reached when GitHub isn't configured: otherwise the OAuth handler answers the callback path.</summary>
    private static ProblemHttpResult GitHubCallback() => GitHubNotConfigured();

    private static ProblemHttpResult GitHubNotConfigured() => ApiProblems.NotFound("GitHub sign-in is not configured.");
}

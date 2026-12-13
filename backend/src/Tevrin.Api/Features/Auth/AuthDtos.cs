using Tevrin.Domain.Access;
using Tevrin.Domain.GitHub;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Api.Features.Auth;

/// <summary>FR-536 (1.0.0): <c>POST /api/auth/logout</c>. <c>endSessionUrl</c> is the auth host's
/// <c>/connect/endsession</c> with <c>client_id</c> and <c>post_logout_redirect_uri</c> (the web app's home); the web app
/// navigates to it so the auth host's session ends too.</summary>
public sealed record LogoutResponse(string EndSessionUrl);

/// <summary>The signed-in user (or a user, for admins).</summary>
public sealed record UserDto(
    Guid Id,
    string Email,
    string Name,
    SystemRole SystemRole,
    string? AvatarUrl,
    bool GithubLinked)
{
    /// <summary>FR-177: the user turned off "Credit me on commits made by Tevrin".</summary>
    public bool CommitCreditOptOut { get; init; }

    /// <summary>FR-483: the account's email is verified (signed in through GitHub, GitLab or Bitbucket, confirmed a link,
    /// or marked by an admin). Only verified emails match a private pack's invite (§4.108).</summary>
    public bool EmailVerified { get; init; }

    public static UserDto From(AppUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new UserDto(user.Id, user.Email ?? string.Empty, user.Name, user.SystemRole, user.AvatarUrl, user.GithubId is not null)
        {
            CommitCreditOptOut = user.CommitCreditOptOut,
            EmailVerified = user.EmailConfirmed,
        };
    }
}

/// <summary>FR-177: <c>PATCH /api/auth/me</c>. <c>commitCreditOptOut</c> is required (else 400 <c>VALIDATION</c>).</summary>
public sealed record UpdateCurrentUserRequest
{
    /// <summary><c>true</c>: commit credit skips this person, and moves on to the next one (§4.25).</summary>
    public bool? CommitCreditOptOut { get; init; }
}

/// <summary>
/// Which sign-in providers are available (the frontend hides "Continue with GitHub" when <c>github</c> is false).
/// <c>githubMode</c> (D-V2-7) says how GitHub sign-in works: <c>app</c> (the Tevrin GitHub App's user authorization flow
/// with PKCE), <c>oauth</c> (the 0.1.0 OAuth App, only while no App is registered) or <c>none</c>; <c>github</c> is
/// <c>githubMode != none</c>. <c>gitlab</c> (FR-131) lists the enabled GitLab instances with an OAuth application: one
/// "Continue with GitLab" button each (<c>GET /api/auth/gitlab/start</c> with <c>instanceId</c> and <c>mode=signin</c>).
/// <c>bitbucket</c> (FR-134) is true when a Bitbucket OAuth consumer is configured: "Continue with Bitbucket"
/// (<c>GET /api/auth/bitbucket/start?mode=signin</c>) and OAuth connect are offered.
/// </summary>
public sealed record AuthProvidersDto(bool Github, GitHubSignInMode GithubMode, IReadOnlyList<GitLab.GitLabInstanceSummaryDto> Gitlab, bool Bitbucket)
{
    /// <summary>FR-483: SMTP is configured, so an account can ask for a verification link
    /// (<c>POST /api/auth/verify-email</c>); when false the Account page offers the other ways (a Git host sign-in, or an
    /// admin).</summary>
    public bool EmailVerification { get; init; }
}

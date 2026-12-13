namespace Tevrin.Domain.Entities;

/// <summary>
/// FR-537, §4.125, §5 <c>sign_in_tickets</c> (1.0.0, M109): a Git-host sign-in handed from <c>api</c> to <c>auth</c>. Only
/// the ticket's SHA-256 hash is stored. Written by <c>api</c>, redeemed by <c>auth</c>, pruned after a day. The rules are
/// <c>Tevrin.Platform.Domain.Accounts.SignInTicketRules</c>.
/// </summary>
public sealed class SignInTicket
{
    public const int PurposeMaxLength = 16;
    public const int IdpMaxLength = 100;
    public const int ProviderKeyMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>SHA-256 of the ticket, lowercase hex (64 characters). Unique.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary><c>sign_in</c> or <c>link</c>.</summary>
    public string Purpose { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    /// <summary><c>github</c>, <c>gitlab:&lt;instanceId&gt;</c> or <c>bitbucket</c>.</summary>
    public string Idp { get; set; } = string.Empty;

    /// <summary>The Git-host account id, for <c>link</c> (the login <c>auth</c> adds on the right password).</summary>
    public string? ProviderKey { get; set; }

    /// <summary>SHA-256 of the browser's <c>tevrin.idp.bind</c> cookie (the <c>idpBinding</c>), lowercase hex.</summary>
    public string BindingHash { get; set; } = string.Empty;

    /// <summary>Where <c>auth</c> continues: its <c>/connect/authorize?…</c> request; empty when there was none.</summary>
    public string ReturnUrl { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    /// <summary>A <c>link</c> ticket whose account password was given on <c>auth</c>.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>Wrong passwords on the Link page (the third burns the ticket).</summary>
    public int PasswordAttempts { get; set; }
}

/// <summary>
/// FR-532, FR-537, §5 <c>sign_in_providers</c> (1.0.0, M109): a "Continue with …" button on <c>auth</c>'s Sign in page.
/// Written by <c>api</c> at start-up and whenever an admin changes a Git host's sign-in settings; read by <c>auth</c>. Never
/// holds a secret.
/// </summary>
public sealed class SignInProvider
{
    public const int KeyMaxLength = 100;
    public const int DisplayNameMaxLength = 200;
    public const int StartPathMaxLength = 500;

    /// <summary><c>github</c>, <c>gitlab:&lt;instanceId&gt;</c> or <c>bitbucket</c>.</summary>
    public string Key { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary><c>api</c>'s start route, a local path (with its query), e.g. <c>/api/auth/github</c>.</summary>
    public string StartPath { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

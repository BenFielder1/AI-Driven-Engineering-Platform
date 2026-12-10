using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Domain.Entities;

/// <summary>FR-473 (1.0.0): whether a developer app may get tokens.</summary>
public enum DeveloperAppStatus
{
    /// <summary>The app gets tokens.</summary>
    Active = 0,

    /// <summary>The token endpoint answers <c>invalid_client</c> (§4.110) and the consumer API 403 <c>APP_DISABLED</c>.</summary>
    Disabled = 1,
}

/// <summary>
/// FR-472 (1.0.0), §5 <c>developer_apps</c>: a user's developer app. Its OpenIddict application (confidential, client
/// credentials) has the same <see cref="ClientId"/>; the client secret lives only there, as OpenIddict's hash (FR-473).
/// One owner (D-1.0.0-8); the name is unique per owner.
/// </summary>
public sealed class DeveloperApp
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid OwnerUserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? WebsiteUrl { get; set; }

    /// <summary>The OpenIddict client id (unique); never changes.</summary>
    public string ClientId { get; set; } = string.Empty;

    public DeveloperAppStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>FR-476: when the app last got an access token (written by the auth host, at most every
    /// <c>DeveloperAppRules.LastUsedResolution</c>); <c>null</c> until then.</summary>
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>FR-497, §4.115 (1.0.0, M103): the LLM binding of the app's runs: the provider; <c>null</c> until set.</summary>
    public LlmProvider? LlmProvider { get; set; }

    /// <summary>FR-497: the binding's model.</summary>
    public string? LlmModel { get; set; }

    /// <summary>FR-497: one of the owner's LLM connections, for a provider that needs a key; the publisher's are never
    /// used (§4.115). Cleared when the connection is deleted.</summary>
    public Guid? LlmCredentialId { get; set; }

    /// <summary>§4.113 (1.0.0, M103): the start of the UTC day <see cref="RunStartsThatDay"/> counts; <c>null</c> before the
    /// app's first run. Deleting workspaces (and their runs) never lowers the count, so the daily quota holds all day.</summary>
    public DateTimeOffset? RunStartsDay { get; set; }

    /// <summary>§4.113: the app's run starts on <see cref="RunStartsDay"/>, raised under the app's row lock with each start.</summary>
    public int RunStartsThatDay { get; set; }

    /// <summary>
    /// Optimistic concurrency token of the owner's edits (PATCH, disable, enable): raised by one on each, and checked
    /// against the value the caller read. Not <c>xmin</c>: the auth host writes <see cref="LastUsedAt"/> while the app gets
    /// tokens, which would move <c>xmin</c> and turn an owner's edit into a spurious 409. Deleting ignores it.
    /// </summary>
    public int Version { get; set; } = 1;
}

/// <summary>
/// FR-475 (1.0.0), §5 <c>initial_access_tokens</c>: a <c>tevrin_iat_…</c> token that lets one RFC 7591 registration
/// (FR-474) create an app owned by <see cref="UserId"/>. Only its SHA-256 hash is stored; valid for one hour and one use.
/// </summary>
public sealed class InitialAccessToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>When a registration used it; a used token never works again.</summary>
    public DateTimeOffset? UsedAt { get; set; }
}

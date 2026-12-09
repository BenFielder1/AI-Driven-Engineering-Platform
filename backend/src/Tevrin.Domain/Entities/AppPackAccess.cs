namespace Tevrin.Domain.Entities;

/// <summary>FR-486, FR-487, §4.109 (1.0.0): the state of an app's grant for a pack (wire values <c>active</c>,
/// <c>removed</c>, <c>blocked</c>, <c>revoked</c>). The transitions are <c>AppAccessRules</c> (Tevrin.Platform.Domain).</summary>
public enum AppPackAccessState
{
    /// <summary>In force: the only state whose app's client holds the pack's <c>scp:pack:&lt;slug&gt;</c> permission.</summary>
    Active = 0,

    /// <summary>The app's owner removed it.</summary>
    Removed = 1,

    /// <summary>The pack's Owner (or an admin) blocked the app.</summary>
    Blocked = 2,

    /// <summary>Ended by a withdrawal or an invite removal.</summary>
    Revoked = 3,
}

/// <summary>
/// FR-486, FR-487, §5 <c>app_pack_access</c> (1.0.0, M102): one app's grant for one pack, unique per (app, pack). Deleting
/// the app deletes it; so does deleting the pack (with its engine project).
/// </summary>
public sealed class AppPackAccess
{
    public Guid AppId { get; set; }

    public Guid PackId { get; set; }

    public AppPackAccessState State { get; set; }

    /// <summary>When the grant last became <c>active</c> (its first request, or a later one after it ended).</summary>
    public DateTimeOffset GrantedAt { get; set; }

    /// <summary>When the state last changed.</summary>
    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>Who changed it last: the audit actor (<c>user:&lt;id&gt;</c> of the app's owner, the pack's Owner or an
    /// admin; the withdrawing or uninviting Owner for a revocation).</summary>
    public string ChangedBy { get; set; } = string.Empty;
}

/// <summary>
/// FR-523, §5 <c>app_pack_secrets</c> (1.0.0, M102): an app's own value for one of a pack's <c>either</c> or
/// <c>consumer</c> secrets, unique per (app, pack, name). The value is Data Protection ciphertext under its own purpose,
/// never returned or logged; only its last 4 characters are shown. <see cref="ConfirmedHosts"/> are the hosts listed when
/// the owner saved or confirmed it (§4.122). Kept when access is removed; deleted with the app or when the owner removes it.
/// </summary>
public sealed class AppPackSecret
{
    public Guid AppId { get; set; }

    public Guid PackId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ValueEncrypted { get; set; } = string.Empty;

    public string Last4 { get; set; } = string.Empty;

    /// <summary>Normalised (lower-case, no trailing dot) and sorted.</summary>
    public IReadOnlyList<string> ConfirmedHosts { get; set; } = [];

    public DateTimeOffset UpdatedAt { get; set; }
}

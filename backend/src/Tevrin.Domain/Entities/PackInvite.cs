namespace Tevrin.Domain.Entities;

/// <summary>
/// FR-482, §5 <c>pack_invites</c> (1.0.0, M101): one invited email address of a pack's private listing (at most 200 per
/// pack). The address is stored trimmed, as its Owner typed it, in a <c>citext</c> column, so (pack, address) is unique
/// case-insensitively (§4.108). Only the pack's Owners (and admins) see the list.
/// </summary>
public sealed class PackInvite
{
    public const int EmailMaxLength = 256;

    public Guid PackId { get; set; }

    public string Email { get; set; } = string.Empty;

    /// <summary>Who added it; <c>null</c> once that account is deleted.</summary>
    public Guid? AddedBy { get; set; }

    public DateTimeOffset AddedAt { get; set; }
}

/// <summary>
/// FR-482 (1.0.0, M101 review): the invite notices a pack has queued, one per (pack, address) ever, so removing and
/// adding an address again never emails it twice. Kept when the invite is removed; deleted with the pack.
/// </summary>
public sealed class PackInviteNotice
{
    public Guid PackId { get; set; }

    /// <summary>The address, as §4.108 normalises it (trimmed, lower-case).</summary>
    public string Email { get; set; } = string.Empty;

    public DateTimeOffset QueuedAt { get; set; }
}

/// <summary>
/// FR-483, §5 (1.0.0, M101): a verification link sent to an account's email by <c>POST /api/auth/verify-email</c>. Only
/// the token's SHA-256 hash is stored; the link confirms once (<see cref="UsedAt"/>), within 24 hours, and only while the
/// account's email is still <see cref="Email"/>.
/// </summary>
public sealed class EmailVerificationLink
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    /// <summary>The address the link was sent to.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>SHA-256 of the token, lowercase hex (64 characters). Unique.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

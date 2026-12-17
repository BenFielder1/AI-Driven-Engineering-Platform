using Tevrin.Domain.Accounts;

namespace Tevrin.Domain.Entities;

/// <summary>FR-590 (1.1.0), §5 <c>user_preferences</c>: one row per user who changed a preference (none: the defaults
/// of <see cref="UserPreferenceRules"/>). Deleted with the user.</summary>
public sealed class UserPreferences
{
    public Guid UserId { get; set; }

    public ThemePreference Theme { get; set; }

    public TimelineVerbosity TimelineVerbosity { get; set; }

    /// <summary>An IANA id, or <see langword="null"/> for none chosen.</summary>
    public string? TimeZone { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>FR-589 (1.1.0), §5 <c>user_avatars</c>: a user's profile picture, the 256 × 256 WebP the server made
/// (≤ 100 KB), and the SHA-256 it is served under. Deleted with the user (D-1.1.0-22).</summary>
public sealed class UserAvatar
{
    public Guid UserId { get; set; }

    public byte[] Content { get; set; } = [];

    /// <summary>SHA-256 of <see cref="Content"/>, lowercase hex (<see cref="AvatarRules.ContentHash"/>).</summary>
    public string ContentHash { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }
}

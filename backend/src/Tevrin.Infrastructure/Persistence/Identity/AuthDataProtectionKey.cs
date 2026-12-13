namespace Tevrin.Infrastructure.Persistence.Identity;

/// <summary>
/// FR-534 (1.0.0), §5 <c>auth_data_protection_keys</c>, D-1.0.0-75: one key of the auth host's Data Protection key ring
/// (application name <c>tevrin-auth</c>), which protects its <c>tevrin.idp</c> cookie and antiforgery tokens only. Read
/// and written by <c>auth</c> only. <see cref="Xml"/> is the key's XML as Data Protection stores it: encrypted with the
/// first <c>Auth:EncryptionCertificates</c> certificate outside Development and the E2E mode. <c>api</c>'s key ring
/// (files on its volume) is a different ring and never stored here.
/// </summary>
public sealed class AuthDataProtectionKey
{
    public int Id { get; set; }

    /// <summary>The key's friendly name (<c>key-{id}</c>), as Data Protection names it.</summary>
    public string? FriendlyName { get; set; }

    public string Xml { get; set; } = string.Empty;
}

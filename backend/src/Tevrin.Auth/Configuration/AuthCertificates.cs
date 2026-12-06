using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Tevrin.Auth.Configuration;

/// <summary>
/// FR-469, SPEC §8.1: loads the signing and encryption certificates from configuration (PFX in base64 with a password).
/// A certificate that can't be read, has no private key or isn't RSA stops the host; the problem names the setting's
/// index, never its value.
/// </summary>
public static class AuthCertificates
{
    /// <summary>The certificates of <paramref name="settings"/> (configuration key <paramref name="key"/>), or the first
    /// problem.</summary>
    public static (IReadOnlyList<X509Certificate2> Certificates, AuthConfigurationProblem? Problem) Load(IList<CertificateSetting> settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var certificates = new List<X509Certificate2>();
        for (var i = 0; i < settings.Count; i++)
        {
            var entry = $"{key}:{i}";
            X509Certificate2 certificate;
            try
            {
                certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(settings[i].Pfx ?? string.Empty), settings[i].Password, StorageFlags);
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                Dispose(certificates);
                return ([], new(entry, "can't be read: Pfx must be a base64 PKCS#12 file and Password its password."));
            }

            if (!certificate.HasPrivateKey || certificate.GetRSAPrivateKey() is not { } rsa)
            {
                certificate.Dispose();
                Dispose(certificates);
                return ([], new(entry, "must be an RSA certificate with its private key."));
            }

            rsa.Dispose();
            certificates.Add(certificate);
        }

        return (certificates, null);
    }

    /// <summary>Keys stay in memory (no user or machine key store), except on Windows, whose CNG needs a key set.</summary>
    private static X509KeyStorageFlags StorageFlags =>
        OperatingSystem.IsWindows() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;

    private static void Dispose(List<X509Certificate2> certificates)
    {
        foreach (var certificate in certificates)
        {
            certificate.Dispose();
        }
    }
}

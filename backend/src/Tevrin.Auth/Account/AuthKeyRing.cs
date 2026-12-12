using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;
using Tevrin.Auth.Configuration;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Auth.Account;

/// <summary>
/// FR-534 (1.0.0), D-1.0.0-75: the auth host's own Data Protection key ring, used only by its <c>tevrin.idp</c> cookie
/// and antiforgery tokens. Application name <c>tevrin-auth</c> (so its keys can never read <c>api</c>'s data, nor the
/// reverse). The keys live in <c>auth_data_protection_keys</c>, because <c>auth</c> has no volume, so every replica and
/// every restart reads the same ring and open sessions stay valid. Outside Development and Testing (the E2E and
/// integration-test modes) the keys are encrypted at rest with the first <c>Auth:EncryptionCertificates</c> certificate,
/// and any of them can decrypt (rotation).
/// </summary>
public static class AuthKeyRing
{
    public const string ApplicationName = "tevrin-auth";

    public static IServiceCollection AddAuthKeyRing(this IServiceCollection services, AuthStartup startup, bool ephemeral)
    {
        ArgumentNullException.ThrowIfNull(startup);
        var builder = services.AddDataProtection().SetApplicationName(ApplicationName);
        services.AddSingleton<AuthKeyRingRepository>();
        services.AddOptions<KeyManagementOptions>()
            .Configure<AuthKeyRingRepository>((options, repository) => options.XmlRepository = repository);

        if (!ephemeral && startup.EncryptionCertificates.Count > 0)
        {
            builder.ProtectKeysWithCertificate(startup.EncryptionCertificates[0]);
            builder.UnprotectKeysWithAnyCertificate([.. startup.EncryptionCertificates]);
        }

        return services;
    }
}

/// <summary>FR-534: Data Protection's key store on <see cref="TevrinDbContext.AuthDataProtectionKeys"/>. Data Protection
/// calls it synchronously, rarely (start-up, key creation every 90 days, the key ring refresh).</summary>
public sealed class AuthKeyRingRepository(IServiceScopeFactory scopes) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        return db.AuthDataProtectionKeys.AsNoTracking()
            .OrderBy(k => k.Id)
            .Select(k => k.Xml)
            .ToList()
            .Select(xml => XElement.Parse(xml))
            .ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        db.AuthDataProtectionKeys.Add(new AuthDataProtectionKey
        {
            FriendlyName = friendlyName,
            Xml = element.ToString(SaveOptions.DisableFormatting),
        });
        db.SaveChanges();
    }
}

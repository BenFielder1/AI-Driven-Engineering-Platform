using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Security;

namespace Tevrin.Platform.Packs;

/// <summary>FR-455, FR-456: a pack's secret values by name with their confirmed hosts, decrypted for one call (a name with
/// no readable value is left out). Shared by the tool test and the runs' <c>IPackSecretSource</c>.</summary>
public static class PackSecretValues
{
    public static async Task<IReadOnlyDictionary<string, PackSecretValue>> LoadAsync(
        TevrinDbContext db, ISecretProtectors protectors, Guid packId, IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, PackSecretValue>(StringComparer.Ordinal);
        if (names.Count == 0)
        {
            return values;
        }

        var wanted = names.ToList();
        var rows = await db.PackSecrets.AsNoTracking()
            .Where(s => s.PackId == packId && wanted.Contains(s.Name) && s.ValueEncrypted != null)
            .Select(s => new { s.Name, s.ValueEncrypted, s.ConfirmedHosts })
            .ToListAsync(cancellationToken);
        var protector = protectors.ForPurpose(SecretPurposes.PackSecret);
        foreach (var row in rows)
        {
            if (protector.TryUnprotect(row.ValueEncrypted!, out var value))
            {
                values[row.Name] = new PackSecretValue(value, row.ConfirmedHosts);
            }
        }

        return values;
    }
}

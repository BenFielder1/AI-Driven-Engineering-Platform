using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

/// <summary>FR-534 (1.0.0), §5 <c>auth_data_protection_keys</c>: an identity <c>int</c> key, the friendly name and the
/// key's XML (no length limit: an encrypted key is a few KB).</summary>
internal sealed class AuthDataProtectionKeyConfiguration : IEntityTypeConfiguration<AuthDataProtectionKey>
{
    public void Configure(EntityTypeBuilder<AuthDataProtectionKey> builder)
    {
        builder.ToTable("auth_data_protection_keys");
        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).UseIdentityByDefaultColumn();
        builder.Property(k => k.FriendlyName).HasMaxLength(200);
        builder.Property(k => k.Xml).IsRequired();
    }
}

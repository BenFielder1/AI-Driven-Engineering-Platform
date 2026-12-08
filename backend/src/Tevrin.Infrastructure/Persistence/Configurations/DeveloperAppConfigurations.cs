using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

/// <summary>
/// FR-472 (1.0.0), §5 <c>developer_apps</c>: unique name per owner (case-insensitive, citext), unique client id,
/// a <c>version</c> concurrency token raised by the owner's edits (not <c>xmin</c>, which the auth host's last-use writes move). The owner's account takes its apps with it. The OpenIddict application is linked by
/// <c>client_id</c> only (no foreign key: OpenIddict's own model keeps <c>client_id</c> a plain unique column), and is
/// created and deleted with the app in one transaction.
/// </summary>
internal sealed class DeveloperAppConfiguration : IEntityTypeConfiguration<DeveloperApp>
{
    public void Configure(EntityTypeBuilder<DeveloperApp> builder)
    {
        builder.ToTable("developer_apps");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        // The limits of DeveloperAppRules (Tevrin.Platform.Domain), which Infrastructure doesn't reference (SPEC §9.2);
        // DeveloperAppModelTests checks that they agree.
        builder.Property(a => a.Name).HasColumnType("citext").HasMaxLength(100).IsRequired();
        builder.Property(a => a.Description).HasMaxLength(1000);
        builder.Property(a => a.WebsiteUrl).HasMaxLength(2000);
        builder.Property(a => a.ClientId).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Status).IsRequired();
        builder.Property(a => a.Version).IsConcurrencyToken();

        builder.HasIndex(a => new { a.OwnerUserId, a.Name }).IsUnique();
        builder.HasIndex(a => a.ClientId).IsUnique();
        builder.HasOne<AppUser>().WithMany().HasForeignKey(a => a.OwnerUserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-475 (1.0.0), §5 <c>initial_access_tokens</c>: the hash is unique; the user's account takes its tokens with it.</summary>
internal sealed class InitialAccessTokenConfiguration : IEntityTypeConfiguration<InitialAccessToken>
{
    public void Configure(EntityTypeBuilder<InitialAccessToken> builder)
    {
        builder.ToTable("initial_access_tokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => new { t.UserId, t.ExpiresAt });
        builder.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

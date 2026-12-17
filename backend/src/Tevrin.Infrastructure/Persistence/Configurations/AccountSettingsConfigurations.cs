using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Accounts;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

/// <summary>FR-590 (1.1.0), §5 <c>user_preferences</c>: one row per user, deleted with the user. Theme and verbosity are
/// snake_case strings (the enum conventions).</summary>
internal sealed class UserPreferencesConfiguration : IEntityTypeConfiguration<UserPreferences>
{
    public void Configure(EntityTypeBuilder<UserPreferences> builder)
    {
        builder.ToTable("user_preferences");
        builder.HasKey(p => p.UserId);
        builder.Property(p => p.UserId).ValueGeneratedNever();
        builder.Property(p => p.Theme).IsRequired();
        builder.Property(p => p.TimelineVerbosity).IsRequired();
        builder.Property(p => p.TimeZone).HasMaxLength(UserPreferenceRules.MaxTimeZoneLength);
        builder.Property(p => p.UpdatedAt).IsRequired();
        builder.HasOne<AppUser>().WithOne().HasForeignKey<UserPreferences>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-589 (1.1.0), §5 <c>user_avatars</c>: one picture per user (≤ 100 KB, a check constraint), deleted with the
/// user, found by its content hash when served.</summary>
internal sealed class UserAvatarConfiguration : IEntityTypeConfiguration<UserAvatar>
{
    public void Configure(EntityTypeBuilder<UserAvatar> builder)
    {
        builder.ToTable("user_avatars", t => t.HasCheckConstraint(
            "ck_user_avatars_content_size", $"octet_length(content) BETWEEN 1 AND {AvatarRules.MaxStoredBytes}"));
        builder.HasKey(a => a.UserId);
        builder.Property(a => a.UserId).ValueGeneratedNever();
        builder.Property(a => a.Content).IsRequired();
        builder.Property(a => a.ContentHash).HasMaxLength(AvatarRules.HashLength).IsFixedLength().IsRequired();
        builder.HasIndex(a => a.ContentHash);
        builder.Property(a => a.UpdatedAt).IsRequired();
        builder.HasOne<AppUser>().WithOne().HasForeignKey<UserAvatar>(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

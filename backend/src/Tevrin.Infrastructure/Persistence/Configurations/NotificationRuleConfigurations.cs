using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

/// <summary>FR-591 (1.1.0), §5 <c>user_notification_rules</c>: keyed by (user, event), so unique per pair; deleted with
/// the user. <c>event</c> and <c>email</c> are snake_case strings (the enum conventions).</summary>
internal sealed class UserNotificationRuleConfiguration : IEntityTypeConfiguration<UserNotificationRule>
{
    public void Configure(EntityTypeBuilder<UserNotificationRule> builder)
    {
        builder.ToTable("user_notification_rules");
        builder.HasKey(r => new { r.UserId, r.Event });
        builder.Property(r => r.Event).IsRequired();
        builder.Property(r => r.InApp).IsRequired();
        builder.Property(r => r.Email).IsRequired();
        builder.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-592 (1.1.0), §5 <c>user_notification_channels</c>: at most 5 per user (checked under the user's row lock),
/// deleted with the user. <c>events</c> is a jsonb array of rule event wire values; the secret is Data Protection
/// ciphertext.</summary>
internal sealed class UserNotificationChannelConfiguration : IEntityTypeConfiguration<UserNotificationChannel>
{
    public void Configure(EntityTypeBuilder<UserNotificationChannel> builder)
    {
        builder.ToTable("user_notification_channels");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Type).IsRequired();
        builder.Property(c => c.Target).HasMaxLength(2048).IsRequired();
        builder.Property(c => c.SecretEncrypted).HasColumnType("text");
        builder.Property(c => c.Events).HasJsonbConversion().HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.Property(c => c.CreatedAt).IsRequired();
        builder.HasIndex(c => c.UserId);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

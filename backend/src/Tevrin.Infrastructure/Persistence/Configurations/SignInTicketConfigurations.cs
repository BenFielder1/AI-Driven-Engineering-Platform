using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

/// <summary>
/// FR-537, §4.125, §5 <c>sign_in_tickets</c> (1.0.0, M109): the ticket hash is unique; deleting the account deletes its
/// tickets; <c>created_at</c> is indexed for the daily pruning.
/// </summary>
internal sealed class SignInTicketConfiguration : IEntityTypeConfiguration<SignInTicket>
{
    public void Configure(EntityTypeBuilder<SignInTicket> builder)
    {
        builder.ToTable("sign_in_tickets");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.Property(t => t.Purpose).HasMaxLength(SignInTicket.PurposeMaxLength).IsRequired();
        builder.Property(t => t.Idp).HasMaxLength(SignInTicket.IdpMaxLength).IsRequired();
        builder.Property(t => t.ProviderKey).HasMaxLength(SignInTicket.ProviderKeyMaxLength);
        builder.Property(t => t.BindingHash).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(t => t.ReturnUrl).HasColumnType("text").IsRequired();
        builder.Property(t => t.PasswordAttempts).HasDefaultValue(0);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => t.UserId);
        builder.HasIndex(t => t.CreatedAt);
    }
}

/// <summary>FR-532, FR-537, §5 <c>sign_in_providers</c> (1.0.0, M109): keyed by the provider key; no secrets.</summary>
internal sealed class SignInProviderConfiguration : IEntityTypeConfiguration<SignInProvider>
{
    public void Configure(EntityTypeBuilder<SignInProvider> builder)
    {
        builder.ToTable("sign_in_providers");
        builder.HasKey(p => p.Key);
        builder.Property(p => p.Key).HasMaxLength(SignInProvider.KeyMaxLength);
        builder.Property(p => p.DisplayName).HasMaxLength(SignInProvider.DisplayNameMaxLength).IsRequired();
        builder.Property(p => p.StartPath).HasMaxLength(SignInProvider.StartPathMaxLength).IsRequired();
    }
}

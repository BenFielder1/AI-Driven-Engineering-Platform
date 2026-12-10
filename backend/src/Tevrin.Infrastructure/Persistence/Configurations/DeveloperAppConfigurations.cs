using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Conversion;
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

        // FR-497 (M103): the LLM binding. Deleting the connection clears the binding (the app's starts then answer
        // PROVIDER_NOT_CONFIGURED until the owner binds another).
        builder.Property(a => a.LlmModel).HasMaxLength(200);
        builder.HasOne<LlmCredential>().WithMany().HasForeignKey(a => a.LlmCredentialId).OnDelete(DeleteBehavior.SetNull);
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

/// <summary>
/// FR-486, FR-487, §4.109, §5 <c>app_pack_access</c> (1.0.0, M102): one row per (app, pack). The app's deletion takes its
/// grants (and its client) with it; deleting a pack (only with its engine project, once withdrawn or never listed) takes
/// its grants too, so no grant outlives the pack.
/// </summary>
internal sealed class AppPackAccessConfiguration : IEntityTypeConfiguration<AppPackAccess>
{
    public void Configure(EntityTypeBuilder<AppPackAccess> builder)
    {
        builder.ToTable("app_pack_access", t => t.HasCheckConstraint("ck_app_pack_access_state", "state IN ('active', 'removed', 'blocked', 'revoked')"));
        builder.HasKey(a => new { a.AppId, a.PackId });
        builder.Property(a => a.State).IsRequired();
        builder.Property(a => a.ChangedBy).HasMaxLength(200).IsRequired();

        builder.HasOne<DeveloperApp>().WithMany().HasForeignKey(a => a.AppId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(a => a.PackId).OnDelete(DeleteBehavior.Cascade);

        // FR-488: the publisher's list of the apps with access to a pack.
        builder.HasIndex(a => a.PackId);
    }
}

/// <summary>
/// FR-523, §5 <c>app_pack_secrets</c> (1.0.0, M102): one value per (app, pack, secret name), encrypted. Deleting the app
/// deletes its values; removing access doesn't (so requesting it again keeps them); deleting the pack deletes them.
/// </summary>
internal sealed class AppPackSecretConfiguration : IEntityTypeConfiguration<AppPackSecret>
{
    public void Configure(EntityTypeBuilder<AppPackSecret> builder)
    {
        builder.ToTable("app_pack_secrets");
        builder.HasKey(s => new { s.AppId, s.PackId, s.Name });
        builder.Property(s => s.Name).HasMaxLength(PackComponentLimits.SecretNameMaxLength).IsRequired();
        builder.Property(s => s.ValueEncrypted).HasColumnType("text").IsRequired();
        builder.Property(s => s.Last4).HasMaxLength(4).IsRequired();
        builder.Property(s => s.ConfirmedHosts).HasJsonbConversion().HasDefaultValueSql("'[]'::jsonb").IsRequired();

        builder.HasOne<DeveloperApp>().WithMany().HasForeignKey(s => s.AppId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(s => s.PackId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => s.PackId);
    }
}

/// <summary>
/// FR-492, §4.112, §5 <c>app_workspaces</c> (1.0.0, M103): unique per (app, pack, subject), one per project. Deleting the
/// project (the workspace or the app delete) deletes the row; the app's own delete removes its workspaces' projects first.
/// A pack with workspaces can't be deleted on its own (its versions are pinned by their runs anyway).
/// </summary>
internal sealed class AppWorkspaceConfiguration : IEntityTypeConfiguration<AppWorkspace>
{
    public void Configure(EntityTypeBuilder<AppWorkspace> builder)
    {
        builder.ToTable("app_workspaces");
        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Subject).HasMaxLength(128).IsRequired();
        builder.HasIndex(w => new { w.AppId, w.PackId, w.Subject }).IsUnique();
        builder.HasIndex(w => w.ProjectId).IsUnique();
        builder.HasIndex(w => w.PackId);

        builder.HasOne<DeveloperApp>().WithMany().HasForeignKey(w => w.AppId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(w => w.PackId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Project>().WithMany().HasForeignKey(w => w.ProjectId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-492, §4.113, §5 <c>idempotency_keys</c> (1.0.0, M103): one row per (app, key). Goes with its run and with the app;
/// rows older than 24 hours are deleted by the daily sweep.
/// </summary>
internal sealed class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
{
    public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
    {
        builder.ToTable("idempotency_keys");
        builder.HasKey(k => new { k.AppId, k.Key });
        builder.Property(k => k.Key).HasMaxLength(128).IsRequired();
        builder.Property(k => k.RequestHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(k => k.CreatedAt);
        builder.HasIndex(k => k.RunId);

        builder.HasOne<DeveloperApp>().WithMany().HasForeignKey(k => k.AppId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Engine.Domain.Entities.PipelineRun>().WithMany().HasForeignKey(k => k.RunId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-498, §5 <c>app_webhooks</c> (1.0.0, M104): an app's webhooks (at most 5, checked under the app's row lock), deleted
/// with the app. <c>events</c> is a jsonb array of event types.
/// </summary>
internal sealed class AppWebhookConfiguration : IEntityTypeConfiguration<AppWebhook>
{
    public void Configure(EntityTypeBuilder<AppWebhook> builder)
    {
        builder.ToTable("app_webhooks");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.Url).HasMaxLength(2000).IsRequired();
        builder.Property(h => h.SecretEncrypted).HasColumnType("text").IsRequired();
        builder.Property(h => h.PreviousSecretEncrypted).HasColumnType("text");
        builder.Property(h => h.Events).HasJsonbConversion().HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.HasIndex(h => h.AppId);

        builder.HasOne<DeveloperApp>().WithMany().HasForeignKey(h => h.AppId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-498, §5 <c>app_webhook_deliveries</c> (1.0.0, M104): deleted with their webhook, and by the sweep after 30 days. The
/// retry pass reads pending rows by <c>next_attempt_at</c>; the Webhooks page lists a webhook's newest first.
/// </summary>
internal sealed class AppWebhookDeliveryConfiguration : IEntityTypeConfiguration<AppWebhookDelivery>
{
    public void Configure(EntityTypeBuilder<AppWebhookDelivery> builder)
    {
        builder.ToTable("app_webhook_deliveries", t => t.HasCheckConstraint("ck_app_webhook_deliveries_status", "status IN ('pending', 'delivered', 'failed')"));
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.EventType).HasMaxLength(32).IsRequired();
        builder.Property(d => d.RunStatus).HasMaxLength(32);
        builder.Property(d => d.Stage).HasMaxLength(64);
        builder.Property(d => d.LastError).HasMaxLength(500);
        builder.HasIndex(d => new { d.WebhookId, d.Id });
        builder.HasIndex(d => new { d.Status, d.NextAttemptAt });
        builder.HasIndex(d => d.CreatedAt);

        builder.HasOne<AppWebhook>().WithMany().HasForeignKey(d => d.WebhookId).OnDelete(DeleteBehavior.Cascade);
    }
}

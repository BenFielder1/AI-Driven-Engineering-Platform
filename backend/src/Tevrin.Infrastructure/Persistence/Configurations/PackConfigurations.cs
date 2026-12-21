using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

/// <summary>
/// §5 <c>packs</c> (1.0.0, PR 2): official packs (seeded by the M86 migration) and, from PR 3, user packs. The slug is
/// unique, case-insensitively, when set; an authoring project has at most one pack.
/// </summary>
internal sealed class PackRecordConfiguration : IEntityTypeConfiguration<PackRecord>
{
    public void Configure(EntityTypeBuilder<PackRecord> builder)
    {
        builder.ToTable("packs");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Kind).IsRequired();
        builder.Property(p => p.Slug).HasColumnType("citext").HasMaxLength(PackRecord.SlugMaxLength);
        builder.Property(p => p.Title).HasMaxLength(PackRecord.TitleMaxLength).IsRequired();
        builder.Property(p => p.RowVersion).IsXminRowVersion();

        builder.HasIndex(p => p.Slug).IsUnique().HasFilter("slug IS NOT NULL");
        builder.HasIndex(p => p.ProjectId).IsUnique().HasFilter("project_id IS NOT NULL");

        // FR-452 (PR 3): a user pack belongs to its authoring engine project and goes with it (with its components and
        // versions). The delete is still refused while another project runs the pack (projects.pack_id, RESTRICT) or any
        // other project's run pins one of its versions (pipeline_runs.pack_version_id). Official packs have no project.
        builder.HasOne<Project>().WithMany().HasForeignKey(p => p.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(p => p.CreatedBy);

        // FR-624 (1.1.0): a project copy's origin. The origin pack and version are never deleted while copies need them
        // (official rows are permanent; PR 8 decides marketplace origins), so losing one only ends the "newer origin" notice.
        builder.Property(p => p.OriginContentHash).HasMaxLength(PackComponentLimits.ContentHashLength);
        builder.Property(p => p.OriginContent).HasColumnType("jsonb"); // FR-624: a copy's starting content
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(p => p.OriginPackId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<PackVersion>().WithMany().HasForeignKey(p => p.OriginVersionId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(p => p.OriginPackId);
        builder.HasIndex(p => p.OriginVersionId);
    }
}

/// <summary>FR-453, §5 <c>pack_agents</c>: unique key per pack; goes with the pack.</summary>
internal sealed class PackAgentConfiguration : IEntityTypeConfiguration<PackAgent>
{
    public void Configure(EntityTypeBuilder<PackAgent> builder)
    {
        builder.ToTable("pack_agents");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Key).HasMaxLength(PackComponentLimits.KeyMaxLength).IsRequired();
        builder.Property(a => a.Title).HasMaxLength(PackComponentLimits.TitleMaxLength).IsRequired();
        builder.Property(a => a.Description).HasColumnType("text").IsRequired();
        builder.Property(a => a.Prompt).HasMaxLength(PackComponentLimits.PromptMaxLength).IsRequired();
        builder.Property(a => a.PromptVersion).HasDefaultValue(1).HasSentinel(0).IsRequired();
        builder.Property(a => a.Model).HasMaxLength(PackComponentLimits.ModelMaxLength);
        builder.Property(a => a.Provider); // FR-609 (1.1.0)
        builder.Property(a => a.Tools).HasJsonbConversion().IsRequired();
        builder.Property(a => a.RowVersion).IsXminRowVersion();

        builder.HasIndex(a => new { a.PackId, a.Key }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(a => a.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-454, §5 <c>pack_artifact_templates</c>: unique key per pack; goes with the pack.</summary>
internal sealed class PackArtifactTemplateConfiguration : IEntityTypeConfiguration<PackArtifactTemplate>
{
    public void Configure(EntityTypeBuilder<PackArtifactTemplate> builder)
    {
        builder.ToTable("pack_artifact_templates");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Key).HasMaxLength(PackComponentLimits.KeyMaxLength).IsRequired();
        builder.Property(t => t.Title).HasMaxLength(PackComponentLimits.TitleMaxLength).IsRequired();
        builder.Property(t => t.Format).IsRequired();
        builder.Property(t => t.Schema).HasColumnType("jsonb");
        builder.Property(t => t.Skeleton).HasColumnType("text");
        builder.Property(t => t.Approval).IsRequired();
        builder.Property(t => t.Cascade).IsRequired();
        builder.Property(t => t.Scope).IsRequired();
        builder.Property(t => t.RowVersion).IsXminRowVersion();

        builder.HasIndex(t => new { t.PackId, t.Key }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(t => t.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-455, §4.107, §5 <c>pack_tools</c>: unique key per pack; goes with the pack.</summary>
internal sealed class PackToolConfiguration : IEntityTypeConfiguration<PackTool>
{
    public void Configure(EntityTypeBuilder<PackTool> builder)
    {
        builder.ToTable("pack_tools", t => t.HasCheckConstraint(
            "ck_pack_tools_method", "method IN ('GET', 'POST', 'PUT', 'PATCH', 'DELETE')"));
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Key).HasMaxLength(PackComponentLimits.KeyMaxLength).IsRequired();
        builder.Property(t => t.Title).HasMaxLength(PackComponentLimits.TitleMaxLength).IsRequired();
        builder.Property(t => t.Description).HasColumnType("text").IsRequired();
        builder.Property(t => t.InputSchema).HasColumnType("jsonb").IsRequired();
        builder.Property(t => t.Method).HasMaxLength(PackComponentLimits.HttpMethodMaxLength).IsRequired();
        builder.Property(t => t.Url).HasMaxLength(PackComponentLimits.UrlMaxLength).IsRequired();
        builder.Property(t => t.Headers).HasJsonbConversion().IsRequired();
        builder.Property(t => t.Tier).IsRequired();
        builder.Property(t => t.RowVersion).IsXminRowVersion();

        builder.HasIndex(t => new { t.PackId, t.Key }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(t => t.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-455, §5 <c>pack_secrets</c>: unique name per pack; goes with the pack. The value is stored like every other secret:
/// Data Protection ciphertext in a <c>text</c> column, with its last 4 characters beside it.
/// </summary>
internal sealed class PackSecretConfiguration : IEntityTypeConfiguration<PackSecret>
{
    public void Configure(EntityTypeBuilder<PackSecret> builder)
    {
        builder.ToTable("pack_secrets");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(PackComponentLimits.SecretNameMaxLength).IsRequired();
        builder.Property(s => s.Description).HasColumnType("text");
        builder.Property(s => s.ProvidedBy).IsRequired();
        builder.Property(s => s.ValueEncrypted).HasColumnType("text");
        builder.Property(s => s.Last4).HasColumnType("text");
        builder.Property(s => s.ConfirmedHosts).HasJsonbConversion().HasDefaultValueSql("'[]'::jsonb").IsRequired(); // FR-455, M91

        builder.HasIndex(s => new { s.PackId, s.Name }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(s => s.PackId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UpdatedBy).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(s => s.UpdatedBy);
    }
}

/// <summary>FR-513, §5 <c>pack_rules</c> (PR 4): unique key per pack; goes with the pack.</summary>
internal sealed class PackRuleConfiguration : IEntityTypeConfiguration<PackRule>
{
    public void Configure(EntityTypeBuilder<PackRule> builder)
    {
        builder.ToTable("pack_rules", t => t.HasCheckConstraint("ck_pack_rules_type", "type IN ('check', 'compute', 'fetch', 'render')"));
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Key).HasMaxLength(PackComponentLimits.KeyMaxLength).IsRequired();
        builder.Property(r => r.Type).IsRequired();
        builder.Property(r => r.Title).HasMaxLength(PackComponentLimits.TitleMaxLength).IsRequired();
        builder.Property(r => r.Definition).HasColumnType("jsonb").IsRequired();
        builder.Property(r => r.Examples).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.Property(r => r.RowVersion).IsXminRowVersion();

        builder.HasIndex(r => new { r.PackId, r.Key }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(r => r.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-458, §5 <c>pack_flows</c>: unique key per pack; goes with the pack.</summary>
internal sealed class PackFlowConfiguration : IEntityTypeConfiguration<PackFlow>
{
    public void Configure(EntityTypeBuilder<PackFlow> builder)
    {
        builder.ToTable("pack_flows");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Key).HasMaxLength(PackComponentLimits.KeyMaxLength).IsRequired();
        builder.Property(f => f.Title).HasMaxLength(PackComponentLimits.TitleMaxLength).IsRequired();
        builder.Property(f => f.Kind).IsRequired();
        builder.Property(f => f.Config).HasColumnType("jsonb").IsRequired();
        builder.Property(f => f.RowVersion).IsXminRowVersion();

        builder.HasIndex(f => new { f.PackId, f.Key }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(f => f.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>FR-459, §5 <c>pack_pipelines</c>: unique key per pack; goes with the pack.</summary>
internal sealed class PackPipelineConfiguration : IEntityTypeConfiguration<PackPipeline>
{
    public void Configure(EntityTypeBuilder<PackPipeline> builder)
    {
        builder.ToTable("pack_pipelines");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Key).HasMaxLength(PackComponentLimits.KeyMaxLength).IsRequired();
        builder.Property(p => p.Title).HasMaxLength(PackComponentLimits.TitleMaxLength).IsRequired();
        builder.Property(p => p.Mode).IsRequired();
        builder.Property(p => p.Canvas).HasColumnType("jsonb");
        builder.Property(p => p.Yaml).HasColumnType("text");
        builder.Property(p => p.RowVersion).IsXminRowVersion();

        builder.HasIndex(p => new { p.PackId, p.Key }).IsUnique();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(p => p.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-463, §4.104, §5 <c>pack_versions</c>: a published version number is unique per pack; a draft is stored once per
/// content hash (published versions always get their own row, so the hash index is partial). A draft has no version
/// number and every other state has one. The versions go with their pack (its authoring project's delete), which a run
/// pinning one of them still refuses (<c>pipeline_runs.pack_version_id</c>).
/// </summary>
internal sealed class PackVersionConfiguration : IEntityTypeConfiguration<PackVersion>
{
    public void Configure(EntityTypeBuilder<PackVersion> builder)
    {
        builder.ToTable("pack_versions", t => t.HasCheckConstraint(
            "ck_pack_versions_state_version", "(state = 'draft') = (version IS NULL)"));
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.Property(v => v.State).IsRequired();
        builder.Property(v => v.Version).HasMaxLength(PackComponentLimits.VersionMaxLength);
        builder.Property(v => v.ContentHash).HasMaxLength(PackComponentLimits.ContentHashLength).IsFixedLength().IsRequired();
        builder.Property(v => v.Snapshot).HasColumnType("jsonb").IsRequired();
        builder.Property(v => v.Notes).HasColumnType("text");

        builder.HasIndex(v => new { v.PackId, v.Version })
            .IsUnique()
            .HasFilter("version IS NOT NULL")
            .HasDatabaseName("ux_pack_versions_pack_id_version");
        builder.HasIndex(v => new { v.PackId, v.ContentHash })
            .IsUnique()
            .HasFilter("state = 'draft'")
            .HasDatabaseName("ux_pack_versions_pack_id_content_hash_draft");

        // The pack's versions, newest first (and the pack cascade).
        builder.HasIndex(v => new { v.PackId, v.CreatedAt }).IsDescending(false, true);

        builder.HasOne<PackRecord>().WithMany().HasForeignKey(v => v.PackId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(v => v.PublishedBy).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(v => v.PublishedBy);
    }
}

/// <summary>
/// FR-480, §5 <c>pack_listings</c> (1.0.0, M101): one listing per pack, keyed by the pack and going with it. Visibility and
/// status are checked strings; the summary is at most 160 characters and the description 10,000.
/// </summary>
internal sealed class PackListingConfiguration : IEntityTypeConfiguration<PackListing>
{
    public void Configure(EntityTypeBuilder<PackListing> builder)
    {
        builder.ToTable("pack_listings", t =>
        {
            t.HasCheckConstraint("ck_pack_listings_visibility", "visibility IN ('public', 'private')");
            t.HasCheckConstraint("ck_pack_listings_status", "status IN ('listed', 'unlisted', 'withdrawn')");
        });
        builder.HasKey(l => l.PackId);
        builder.Property(l => l.PackId).ValueGeneratedNever();
        builder.Property(l => l.Visibility).IsRequired();
        builder.Property(l => l.Status).IsRequired();
        builder.Property(l => l.Summary).HasMaxLength(PackListing.SummaryMaxLength).IsRequired();
        builder.Property(l => l.Description).HasMaxLength(PackListing.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.Tags).HasJsonbConversion().HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.Property(l => l.RowVersion).IsXminRowVersion();

        builder.HasOne<PackRecord>().WithOne().HasForeignKey<PackListing>(l => l.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-482, §5 <c>pack_invites</c> (1.0.0, M101): one row per (pack, address); the address is <c>citext</c>, so the pair is
/// unique case-insensitively (§4.108). Deleting the pack deletes its invites; deleting the inviter keeps them.
/// </summary>
internal sealed class PackInviteConfiguration : IEntityTypeConfiguration<PackInvite>
{
    public void Configure(EntityTypeBuilder<PackInvite> builder)
    {
        builder.ToTable("pack_invites");
        builder.HasKey(i => new { i.PackId, i.Email });
        builder.Property(i => i.Email).HasColumnType("citext").HasMaxLength(PackInvite.EmailMaxLength).IsRequired();

        builder.HasOne<PackRecord>().WithMany().HasForeignKey(i => i.PackId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(i => i.AddedBy).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(i => i.AddedBy);
    }
}

/// <summary>FR-482 (1.0.0, M101): one notice per (pack, address) ever; deleting the pack deletes them.</summary>
internal sealed class PackInviteNoticeConfiguration : IEntityTypeConfiguration<PackInviteNotice>
{
    public void Configure(EntityTypeBuilder<PackInviteNotice> builder)
    {
        builder.ToTable("pack_invite_notices");
        builder.HasKey(n => new { n.PackId, n.Email });
        builder.Property(n => n.Email).HasColumnType("citext").HasMaxLength(PackInvite.EmailMaxLength).IsRequired();
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(n => n.PackId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// FR-483 (1.0.0, M101): email verification links. The token hash is unique; deleting the account deletes its links.
/// </summary>
internal sealed class EmailVerificationLinkConfiguration : IEntityTypeConfiguration<EmailVerificationLink>
{
    public void Configure(EntityTypeBuilder<EmailVerificationLink> builder)
    {
        builder.ToTable("email_verification_links");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Email).HasColumnType("citext").HasMaxLength(PackInvite.EmailMaxLength).IsRequired();
        builder.Property(l => l.TokenHash).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.HasIndex(l => l.TokenHash).IsUnique();

        builder.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => l.UserId);
    }
}

/// <summary>FR-444, §4.102, §5 <c>engine_project_moves</c>: one row per moved (SDLC project, official pack) pair.</summary>
internal sealed class EngineProjectMoveConfiguration : IEntityTypeConfiguration<EngineProjectMove>
{
    public void Configure(EntityTypeBuilder<EngineProjectMove> builder)
    {
        builder.ToTable("engine_project_moves");
        builder.HasKey(m => new { m.SourceProjectId, m.PackId });

        builder.HasOne<Project>().WithMany().HasForeignKey(m => m.SourceProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Project>().WithMany().HasForeignKey(m => m.EngineProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(m => m.PackId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => m.EngineProjectId);
        builder.HasIndex(m => m.PackId);
    }
}

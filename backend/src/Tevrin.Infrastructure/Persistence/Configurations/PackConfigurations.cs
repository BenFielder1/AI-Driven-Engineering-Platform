using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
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

        // The authoring project (PR 3); deleting it leaves the pack's row, unbound (PR 3 decides what a user pack's
        // deletion does to the projects that run it).
        builder.HasOne<Project>().WithMany().HasForeignKey(p => p.ProjectId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(p => p.CreatedBy);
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

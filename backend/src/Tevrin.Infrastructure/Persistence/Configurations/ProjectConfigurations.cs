using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence.Configurations;

internal static class ConfigurationExtensions
{
    /// <summary>Maps <paramref name="property"/> to PostgreSQL's <c>xmin</c> system column as an optimistic
    /// concurrency token (no physical column is created).</summary>
    public static void IsXminRowVersion(this PropertyBuilder<uint> property) =>
        property.HasColumnName("xmin").HasColumnType("xid").IsRowVersion();
}

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        // FR-440, §5: an SDLC project has no pack; an engine or app project always has one.
        // FR-631, §4.136: the Owner may set 40 to 200 tool calls per step. FR-636, §4.137: and 1 to 3 steps at once.
        builder.ToTable("projects", t =>
        {
            t.HasCheckConstraint("ck_projects_kind_pack_id", "(kind = 'sdlc') = (pack_id IS NULL)");
            t.HasCheckConstraint("ck_projects_max_step_tool_calls", "max_step_tool_calls BETWEEN 40 AND 200");
            t.HasCheckConstraint("ck_projects_max_parallel_steps", $"max_parallel_steps BETWEEN {ParallelSteps.MinSetting} AND {ParallelSteps.MaxSetting}");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Name).HasMaxLength(200).IsRequired();
        builder.Property(p => p.Slug).HasMaxLength(100).IsRequired();
        builder.Property(p => p.Idea).IsRequired();
        builder.Property(p => p.ComplianceThreshold).HasPrecision(3, 2);
        RetiredBuildColumns.Map(builder);

        // FR-614: engine and app projects keep their default approval mode in approval_mode; Build projects leave it null.
        builder.Property(p => p.DefaultApprovalMode).HasColumnName("approval_mode");

        // FR-258, §5: existing rows get 5. The sentinel is the default, so an explicit 0 (check off) is still written.
        builder.Property(p => p.MaxBuildFixAttempts)
            .HasDefaultValue(ProjectDefaults.MaxBuildFixAttempts)
            .HasSentinel(ProjectDefaults.MaxBuildFixAttempts)
            .IsRequired();

        // FR-631 (M132): existing rows get 80. The sentinel is the default, so any other value (even 0) reaches the CHECK.
        builder.Property(p => p.MaxStepToolCalls)
            .HasDefaultValue(ProjectDefaults.MaxStepToolCalls)
            .HasSentinel(ProjectDefaults.MaxStepToolCalls)
            .IsRequired();

        // FR-636 (M133): existing rows get 1 (one step at a time). The sentinel is the default, so 0 reaches the CHECK.
        builder.Property(p => p.MaxParallelSteps)
            .HasDefaultValue(ProjectDefaults.MaxParallelSteps)
            .HasSentinel(ProjectDefaults.MaxParallelSteps)
            .IsRequired();
        builder.Property(p => p.ReleasedVersion).HasColumnType("text");
        builder.Property(p => p.DevelopmentVersion).HasColumnType("text");
        builder.Property(p => p.MergeStrategy).HasDefaultValue(MergeStrategy.TevrinMerges).IsRequired();
        builder.Property(p => p.TagPrefix).HasColumnType("text").HasDefaultValue(ReleaseVersion.DefaultTagPrefix).IsRequired();
        builder.PrimitiveCollection(p => p.StackPacks).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]").IsRequired();
        builder.Property(p => p.RowVersion).IsXminRowVersion();

        // FR-440, §5 (1.0.0): existing rows become sdlc (the column default); engine and app projects name their pack.
        builder.Property(p => p.Kind).HasDefaultValue(ProjectKind.Sdlc).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(EngineProjectRules.DescriptionMaxLength);
        builder.HasOne<PackRecord>().WithMany().HasForeignKey(p => p.PackId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.PackId);

        // FR-440: the projects list filters by kind (sdlc by default, or engine).
        builder.HasIndex(p => p.Kind);

        // current_release_version_id points at the version the lifecycle state belongs to. Its FK (ON DELETE SET NULL) is
        // DEFERRABLE INITIALLY DEFERRED and created in SQL by the ReleaseVersions migration, not mapped as a relationship:
        // a project and its first version reference each other and are inserted in one SaveChanges.

        builder.HasIndex(RetiredBuildColumns.Status, RetiredBuildColumns.CurrentPhase);
        builder.HasIndex(p => p.CurrentReleaseVersionId);

        // §5: the project list filter ?pack= (stack_packs @> ARRAY[pack]).
        builder.HasIndex(p => p.StackPacks).HasMethod("gin").HasDatabaseName("ix_projects_stack_packs");
    }
}

/// <summary>
/// FR-614, FR-615 (1.1.0, PR 4): the <c>projects</c> columns that held a Build project's lifecycle state before it moved to
/// the pipeline run (<c>approval_mode</c> stays mapped for engine and app projects, <see cref="Project.DefaultApprovalMode"/>,
/// and is null for Build projects). They are shadow properties, nullable, so the schema keeps them for a rollback to the previous release
/// (<c>deploy/scripts/rollback-1.1.0-state.sql</c> copies the runs' state back onto them); no code reads or writes them,
/// and PR 7 drops them (M135). New rows leave them null (the review counters take their column default, 0).
/// </summary>
internal static class RetiredBuildColumns
{
    public const string CurrentPhase = "CurrentPhase";
    public const string Status = "Status";
    public const string Checkpoint = "Checkpoint";
    public const string ReviewCycle = "ReviewCycle";
    public const string ExtraReviewCycles = "ExtraReviewCycles";

    private const int EnumMaxLength = 32;

    public static void Map(EntityTypeBuilder<Project> builder)
    {
        builder.Property<string?>(CurrentPhase).HasMaxLength(EnumMaxLength);
        builder.Property<string?>(Status).HasMaxLength(EnumMaxLength);
        builder.Property<int?>(Checkpoint);
        builder.Property<int?>(ReviewCycle).HasDefaultValue(0);
        builder.Property<int?>(ExtraReviewCycles).HasDefaultValue(0);
    }
}

internal sealed class ReleaseVersionConfiguration : IEntityTypeConfiguration<ReleaseVersion>
{
    public void Configure(EntityTypeBuilder<ReleaseVersion> builder)
    {
        builder.ToTable("release_versions");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.Property(v => v.Version).HasColumnType("text").IsRequired();
        builder.Property(v => v.Tag).HasMaxLength(100);
        builder.Property(v => v.TagPrefix).HasColumnType("text").HasDefaultValue(ReleaseVersion.DefaultTagPrefix).IsRequired();
        builder.Property(v => v.BaseTag).HasMaxLength(100);
        builder.Property(v => v.BaseCommitSha).HasMaxLength(64);
        builder.Property(v => v.MergeCommitSha).HasMaxLength(64);
        builder.Property(v => v.BranchName).HasMaxLength(255);
        builder.Property(v => v.PullRequestUrl).HasMaxLength(500);
        builder.Property(v => v.Request).HasColumnType("text").IsRequired();
        builder.Property(v => v.StackComposition).HasColumnType("jsonb");

        // FR-178, §5: existing rows become manual; additive, safe for rolling updates.
        builder.Property(v => v.StackSource).HasDefaultValue(StackSource.Manual).HasSentinel(StackSource.Manual).IsRequired();
        builder.Property(v => v.CatalogVersion).HasColumnType("text");
        builder.Property(v => v.CatalogHash).HasColumnType("text");
        builder.Property(v => v.PresetId).HasMaxLength(100);
        builder.Property(v => v.PresetVersion).HasMaxLength(50);
        builder.Property(v => v.PresetHash).HasMaxLength(64);
        builder.Property(v => v.RowVersion).IsXminRowVersion();

        builder.HasOne<Project>().WithMany().HasForeignKey(v => v.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(v => v.StartedBy).OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(v => new { v.ProjectId, v.Version }).IsUnique();

        // §4.10: at most one version in development or awaiting merge per project, enforced by the database.
        builder.HasIndex(v => v.ProjectId)
            .IsUnique()
            .HasFilter("status IN ('in_development', 'awaiting_merge')")
            .HasDatabaseName("ux_release_versions_project_id_open");
        builder.HasIndex(v => v.StartedBy);
    }
}

internal sealed class ProjectMembershipConfiguration : IEntityTypeConfiguration<ProjectMembership>
{
    public void Configure(EntityTypeBuilder<ProjectMembership> builder)
    {
        builder.ToTable("project_members");
        builder.HasKey(m => new { m.ProjectId, m.UserId });
        builder.HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProjectGitSettingsConfiguration : IEntityTypeConfiguration<ProjectGitSettings>
{
    public void Configure(EntityTypeBuilder<ProjectGitSettings> builder)
    {
        // FR-82: a github_app project always names its installation and repo. FR-136: a GitLab or Bitbucket project
        // always names its instance and repo.
        builder.ToTable("project_git_settings", t =>
        {
            t.HasCheckConstraint(
                "ck_project_git_settings_github_app_repo",
                "provider <> 'github_app' OR (installation_id IS NOT NULL AND repo_id IS NOT NULL AND repo_full_name IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_project_git_settings_git_host_repo",
                "provider NOT IN ('gitlab', 'bitbucket') OR (instance_id IS NOT NULL AND external_repo_id IS NOT NULL AND repo_full_name IS NOT NULL)");
        });

        // FR-177: the sentinel makes EF write an explicit false, which a plain bool default would swallow on insert.
        builder.Property(s => s.CommitCreditEnabled).IsRequired().HasDefaultValue(true).HasSentinel(true);
        builder.HasKey(s => s.ProjectId);
        builder.Property(s => s.RepoUrl).HasMaxLength(500);
        builder.Property(s => s.DefaultBranch).HasMaxLength(255).IsRequired();
        builder.Property(s => s.RepoFullName).HasColumnType("text");
        builder.HasOne<Project>().WithOne().HasForeignKey<ProjectGitSettings>(s => s.ProjectId).OnDelete(DeleteBehavior.Cascade);

        // Lookups by installation (installation removed / repositories changed).
        builder.HasIndex(s => s.InstallationId);

        // FR-136: the instance (an instance in use can't be removed, FR-130), the binding Owner's connection and the Owner
        // who bound it; deleting the connection or the user clears the binding (the lost-binding flow takes over).
        builder.Property(s => s.ExternalRepoId).HasMaxLength(100);
        builder.HasOne<GitHostInstance>().WithMany().HasForeignKey(s => s.InstanceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<GitConnection>().WithMany().HasForeignKey(s => s.GitConnectionId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.BoundByUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(s => s.InstanceId);
        builder.HasIndex(s => s.GitConnectionId);
        builder.HasIndex(s => s.BoundByUserId);
    }
}

internal sealed class GitHubAppConfiguration : IEntityTypeConfiguration<GitHubApp>
{
    /// <summary>Shadow column that is always <c>true</c>; its unique index allows at most one App row (FR-80).</summary>
    public const string SingletonColumn = "Singleton";

    public void Configure(EntityTypeBuilder<GitHubApp> builder)
    {
        builder.ToTable("github_apps");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Slug).HasColumnType("text").IsRequired();
        builder.Property(a => a.OwnerLogin).HasColumnType("text").IsRequired();
        builder.Property(a => a.OwnerType).IsRequired();
        builder.Property(a => a.ClientId).HasColumnType("text").IsRequired();
        builder.Property(a => a.ClientSecretEncrypted).HasColumnType("text").IsRequired();
        builder.Property(a => a.PrivateKeyEncrypted).HasColumnType("text").IsRequired();
        builder.Property(a => a.Permissions).HasJsonbConversion().IsRequired();
        builder.Property(a => a.HtmlUrl).HasColumnType("text");
        builder.Property(a => a.CreatedAt).IsRequired();

        // Single row: a stored generated constant with a unique index. A second INSERT fails with 23505 on
        // ux_github_apps_singleton; replacing the App is an UPDATE (or DELETE + INSERT).
        builder.Property<bool>(SingletonColumn).HasComputedColumnSql("true", stored: true);
        builder.HasIndex(SingletonColumn).IsUnique().HasDatabaseName("ux_github_apps_singleton");
    }
}

internal sealed class GitHubConnectionConfiguration : IEntityTypeConfiguration<GitHubConnection>
{
    public void Configure(EntityTypeBuilder<GitHubConnection> builder)
    {
        builder.ToTable("github_connections");
        builder.HasKey(c => c.UserId);
        builder.Property(c => c.UserId).ValueGeneratedNever();
        builder.Property(c => c.Login).HasColumnType("text").IsRequired();
        builder.Property(c => c.AccessTokenEncrypted).HasColumnType("text").IsRequired();
        builder.Property(c => c.RefreshTokenEncrypted).HasColumnType("text");
        builder.Property(c => c.Status).IsRequired();
        builder.Property(c => c.UpdatedAt).IsRequired();
        builder.Property(c => c.RowVersion).IsXminRowVersion();
        builder.HasOne<AppUser>().WithOne().HasForeignKey<GitHubConnection>(c => c.UserId).OnDelete(DeleteBehavior.Cascade);

        // One Tevrin user per GitHub account.
        builder.HasIndex(c => c.GithubUserId).IsUnique();
    }
}

internal sealed class ProjectLlmSettingsConfiguration : IEntityTypeConfiguration<ProjectLlmSettings>
{
    public void Configure(EntityTypeBuilder<ProjectLlmSettings> builder)
    {
        builder.ToTable("project_llm_settings");
        builder.HasKey(s => s.ProjectId);
        builder.Property(s => s.DefaultModel).HasMaxLength(100).IsRequired();
        // FR-606, FR-607 (1.1.0): { agent: { provider, model } } (M126AgentModels converted the 1.0.0 { agent: model }).
        builder.Property(s => s.ModelsByAgent).HasJsonbConversion().IsRequired();
        builder.HasOne<Project>().WithOne().HasForeignKey<ProjectLlmSettings>(s => s.ProjectId).OnDelete(DeleteBehavior.Cascade);

        // FR-79: the bound connection and the Owner who bound it; deleting either clears the binding.
        builder.HasOne<LlmCredential>().WithMany().HasForeignKey(s => s.CredentialId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.BoundByUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(s => s.CredentialId);
        builder.HasIndex(s => s.BoundByUserId);
    }
}

/// <summary>FR-607 (1.1.0), §5: a project's connection for a provider other than its default one.</summary>
internal sealed class ProjectLlmConnectionConfiguration : IEntityTypeConfiguration<ProjectLlmConnection>
{
    public void Configure(EntityTypeBuilder<ProjectLlmConnection> builder)
    {
        builder.ToTable("project_llm_connections");
        builder.HasKey(c => new { c.ProjectId, c.Provider }); // unique (project_id, provider)
        builder.Property(c => c.Provider).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(c => c.ProjectId).OnDelete(DeleteBehavior.Cascade);

        // Deleting the connection, or its Owner, removes the binding (FR-79: runs then refuse to start, FR-610).
        builder.HasOne<LlmCredential>().WithMany().HasForeignKey(c => c.CredentialId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.BoundByUserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => c.CredentialId);
        builder.HasIndex(c => c.BoundByUserId);
    }
}

internal sealed class LlmCredentialConfiguration : IEntityTypeConfiguration<LlmCredential>
{
    public void Configure(EntityTypeBuilder<LlmCredential> builder)
    {
        builder.ToTable("llm_credentials", t => t.HasCheckConstraint(
            "ck_llm_credentials_provider", "provider IN ('anthropic', 'openai', 'gemini', 'xai', 'mistral', 'openrouter')"));
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Provider).IsRequired();
        builder.Property(c => c.Label).HasColumnType("text").IsRequired();
        builder.Property(c => c.SecretEncrypted).HasColumnType("text").IsRequired();
        builder.Property(c => c.Last4).HasColumnType("text").IsRequired();
        builder.Property(c => c.Status).IsRequired();
        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => c.UserId);
    }
}

internal sealed class ProjectNotificationSettingsConfiguration : IEntityTypeConfiguration<ProjectNotificationSettings>
{
    public void Configure(EntityTypeBuilder<ProjectNotificationSettings> builder)
    {
        builder.ToTable("project_notification_settings");
        builder.HasKey(s => s.ProjectId);
        builder.Property(s => s.Channels).HasJsonbConversion().IsRequired();
        builder.HasOne<Project>().WithOne().HasForeignKey<ProjectNotificationSettings>(s => s.ProjectId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StateTransitionConfiguration : IEntityTypeConfiguration<StateTransition>
{
    public void Configure(EntityTypeBuilder<StateTransition> builder)
    {
        builder.ToTable("state_transitions");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Actor).HasMaxLength(200).IsRequired();
        builder.Property(t => t.Reason).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ReleaseVersion>().WithMany().HasForeignKey(t => t.ReleaseVersionId).OnDelete(DeleteBehavior.NoAction);

        // FR-294, §4.51: the run and the generic transition kind (nullable in 0.7.0, D-0.7.0-28).
        builder.HasOne<PipelineRun>().WithMany().HasForeignKey(t => t.PipelineRunId).OnDelete(DeleteBehavior.NoAction);

        // §8: the run timeline reads by run in time order (FR-300).
        builder.HasIndex(t => new { t.PipelineRunId, t.CreatedAt });

        // Kept explicitly: the composite index would otherwise replace the foreign-key index (expand only).
        builder.HasIndex(t => t.PipelineRunId);
        builder.Property(t => t.Kind).HasMaxLength(TevrinDbContext.EnumMaxLength);
        builder.HasIndex(t => new { t.ProjectId, t.CreatedAt });
        builder.HasIndex(t => new { t.ProjectId, t.ReleaseVersionId });
        builder.HasIndex(t => t.ReleaseVersionId);
    }
}

internal sealed class RollbackEventConfiguration : IEntityTypeConfiguration<RollbackEvent>
{
    public void Configure(EntityTypeBuilder<RollbackEvent> builder)
    {
        builder.ToTable("rollback_events");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Reason).IsRequired();
        builder.Property(r => r.TriggeredBy).HasMaxLength(200).IsRequired();
        builder.PrimitiveCollection(r => r.InvalidatedArtifactIds).HasColumnType("uuid[]").IsRequired();
        builder.PrimitiveCollection(r => r.ResetStepIds).HasColumnType("uuid[]").IsRequired();
        builder.PrimitiveCollection(r => r.RequeuedStepIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'::uuid[]").IsRequired();
        builder.PrimitiveCollection(r => r.CancelledGateIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'::uuid[]").IsRequired();
        builder.PrimitiveCollection(r => r.CancelledJobIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'::uuid[]").IsRequired();
        builder.Property(r => r.RestoredPhase).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(r => r.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ReleaseVersion>().WithMany().HasForeignKey(r => r.ReleaseVersionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(r => new { r.ProjectId, r.CreatedAt });
        builder.HasIndex(r => new { r.ProjectId, r.ReleaseVersionId });
        builder.HasIndex(r => r.ReleaseVersionId);
    }
}

internal sealed class ReleaseConfiguration : IEntityTypeConfiguration<Release>
{
    public void Configure(EntityTypeBuilder<Release> builder)
    {
        builder.ToTable("releases");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Tag).HasMaxLength(100).IsRequired();
        builder.Property(r => r.MergeCommitSha).HasMaxLength(64);
        builder.Property(r => r.PrUrl).HasMaxLength(500);
        builder.Property(r => r.GithubReleaseUrl).HasMaxLength(500);
        builder.Property(r => r.MergeReasons).HasColumnType("jsonb");
        builder.Property(r => r.Attempt).HasDefaultValue(1);
        builder.Property(r => r.ErrorCode).HasMaxLength(32);
        builder.Property(r => r.ErrorMessage).HasColumnName("error_message");
        builder.PrimitiveCollection(r => r.ConflictingFiles).HasColumnType("text[]").IsRequired();
        builder.Property(r => r.ReleaseNotes).HasColumnType("text");
        builder.HasOne<Project>().WithMany().HasForeignKey(r => r.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ReleaseVersion>().WithMany().HasForeignKey(r => r.ReleaseVersionId).OnDelete(DeleteBehavior.NoAction);

        // FR-154: the release's Supabase migration run (§5); the run outlives nothing, so deleting it clears the link.
        builder.HasOne<DatabaseMigrationRun>().WithMany().HasForeignKey(r => r.MigrationRunId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(r => r.MigrationRunId);

        // One row per attempt, numbered per (release version, checkpoint): checkpoints restart in every release version,
        // and 0.1.0 data may hold several succeeded attempts of one checkpoint (re-release after a rollback).
        builder.HasIndex(r => new { r.ReleaseVersionId, r.Checkpoint, r.Attempt })
            .IsUnique()
            .HasDatabaseName("ux_releases_release_version_id_checkpoint_attempt");
        builder.HasIndex(r => new { r.ProjectId, r.ReleaseVersionId });
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Persistence;

/// <summary>
/// D-0.7.0-12: the engine's part of the one Tevrin database. The host's DbContext applies
/// <see cref="ApplyTevrinEngineConventions"/> in <c>ConfigureConventions</c> and <see cref="ApplyTevrinEngineModel"/> in
/// <c>OnModelCreating</c>; migrations stay with the host (Tevrin.Infrastructure). The engine configures its tables, columns
/// and indexes; relationships to host tables (projects, users, gates) and host-only indexes stay in the host's
/// configurations of the same entities.
/// </summary>
public static class TevrinEngineModel
{
    /// <summary>Max length of enum wire-value columns.</summary>
    public const int EnumMaxLength = 32;

    /// <summary>Max length of pipeline, pack, stage and status ids.</summary>
    public const int IdMaxLength = 100;

    /// <summary>Every engine enum is stored as its snake_case wire value (<see cref="EnumWireConverter{TEnum}"/>).</summary>
    public static ModelConfigurationBuilder ApplyTevrinEngineConventions(this ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        MapEnum<ApprovalMode>(configurationBuilder);
        MapEnum<ArtifactStatus>(configurationBuilder);
        MapEnum<GateStatus>(configurationBuilder);
        MapEnum<EscalationDecision>(configurationBuilder);
        MapEnum<AgentRunStatus>(configurationBuilder);
        MapEnum<LlmProvider>(configurationBuilder);
        MapEnum<JobStatus>(configurationBuilder);
        MapEnum<NotificationDeliveryStatus>(configurationBuilder);
        MapEnum<ApprovalLinkDecision>(configurationBuilder);
        MapEnum<GenericRunStatus>(configurationBuilder);
        MapEnum<ArtifactScope>(configurationBuilder);
        MapEnum<AgentFeedbackSource>(configurationBuilder);
        MapEnum<OutcomeScoreKind>(configurationBuilder);
        return configurationBuilder;
    }

    /// <summary>The engine's tables: <c>events</c>, <c>jobs</c>, <c>notifications</c>, <c>notification_deliveries</c>,
    /// <c>approval_links</c>, <c>artifacts</c>, <c>approval_gates</c>, <c>pipeline_definitions</c>, <c>pipeline_runs</c>,
    /// <c>agent_runs</c>, <c>stage_executions</c>, <c>pipeline_schedules</c>, <c>pipeline_webhooks</c>,
    /// <c>webhook_deliveries</c>, <c>agent_feedback</c> and <c>outcome_scores</c>.</summary>
    public static ModelBuilder ApplyTevrinEngineModel(this ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Entity<AuditEvent>(b =>
        {
            b.ToTable("events");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Type).HasMaxLength(100).IsRequired();
            b.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
            b.Property(e => e.Actor).HasMaxLength(200).IsRequired();

            b.HasIndex(e => new { e.ProjectId, e.CreatedAt });
            b.HasIndex(e => e.Type);

            // FR-51 cross-project admin list: ORDER BY created_at DESC, id DESC.
            b.HasIndex(e => new { e.CreatedAt, e.Id }, "ix_events_created_at_id").IsDescending(true, true);
        });

        builder.Entity<Job>(b =>
        {
            b.ToTable("jobs");
            b.HasKey(j => j.Id);
            b.Property(j => j.Id).ValueGeneratedNever();
            b.Property(j => j.Type).HasMaxLength(100).IsRequired();
            b.Property(j => j.Payload).HasColumnType("jsonb").IsRequired();
            b.Property(j => j.LockedBy).HasMaxLength(200);

            // Claim query: WHERE status = 'queued' AND run_after <= now ORDER BY run_after FOR UPDATE SKIP LOCKED.
            b.HasIndex(j => new { j.Status, j.RunAfter });

            // Plain FK index (the host's partial unique index on project_id doesn't serve the project cascade or
            // per-project lookups).
            b.HasIndex(j => j.ProjectId, "ix_jobs_project_id");
        });

        builder.Entity<Notification>(b =>
        {
            b.ToTable("notifications");
            b.HasKey(n => n.Id);
            b.Property(n => n.Id).ValueGeneratedNever();
            b.Property(n => n.Type).HasMaxLength(100).IsRequired();
            b.Property(n => n.Title).HasMaxLength(300).IsRequired();
            b.Property(n => n.Body).IsRequired();
            b.Property(n => n.Link).HasMaxLength(1000).IsRequired();
            b.Property(n => n.NotificationKey).HasMaxLength(300);

            // Unread count: WHERE user_id = @u AND read_at IS NULL.
            b.HasIndex(n => new { n.UserId, n.ReadAt });

            // Keyset paging, newest first: WHERE user_id = @u AND (created_at, id) < (@c, @i) ORDER BY created_at DESC, id DESC.
            b.HasIndex(n => new { n.UserId, n.CreatedAt, n.Id }, "ix_notifications_user_id_created_at_id")
                .IsDescending(false, true, true)
                .HasDatabaseName("ix_notifications_user_id_created_at_id");

            // FR-49: one in-app notification per (user, logical notification); keyless notifications are not deduplicated.
            b.HasIndex(n => new { n.UserId, n.NotificationKey }, "ux_notifications_user_id_notification_key")
                .IsUnique()
                .HasFilter("notification_key IS NOT NULL")
                .HasDatabaseName("ux_notifications_user_id_notification_key");
        });

        builder.Entity<NotificationDelivery>(b =>
        {
            b.ToTable("notification_deliveries");
            b.HasKey(d => d.Id);
            b.Property(d => d.Id).ValueGeneratedNever();
            b.Property(d => d.NotificationKey).HasMaxLength(300).IsRequired();
            b.Property(d => d.Channel).HasMaxLength(100).IsRequired();

            b.HasIndex(d => new { d.NotificationKey, d.Channel }).IsUnique();

            // Retry sweep: WHERE status = 'pending' AND next_attempt_at <= now ORDER BY next_attempt_at.
            b.HasIndex(d => new { d.Status, d.NextAttemptAt });
        });

        builder.Entity<ApprovalLink>(b =>
        {
            b.ToTable("approval_links");
            b.HasKey(l => l.Id);
            b.Property(l => l.Id).ValueGeneratedNever();
            b.Property(l => l.NonceHash).HasMaxLength(64).IsRequired();

            b.HasIndex(l => l.NonceHash).IsUnique();
        });

        builder.Entity<Artifact>(b =>
        {
            b.ToTable("artifacts");
            b.HasKey(a => a.Id);
            b.Property(a => a.Id).ValueGeneratedNever();

            // FR-270, FR-274: the artifact key (a pack's artifact keys), the same column as the 0.6.1 enum.
            b.Property(a => a.Type).HasMaxLength(EnumMaxLength);
            b.Property(a => a.Content).IsRequired();
            b.Property(a => a.ContentHash).HasMaxLength(64).IsRequired();
            XminRowVersion(b.Property(a => a.RowVersion));

            // Artifact versions keep counting across release versions (FR-58, FR-59), so uniqueness stays per project.
            // FR-334: that holds for rows with a release version (the SDLC); a subject-less run's artifacts count per run.
            b.HasIndex(a => new { a.ProjectId, a.Type, a.Version }, "ix_artifacts_project_id_type_version")
                .IsUnique()
                .HasFilter("release_version_id IS NOT NULL");
            // FR-343–FR-349: variants of one version coexist; NULLS NOT DISTINCT so two rows without a variant still collide.
            // FR-355, §5: so do a map stage's item outputs (one collection, one row per item index).
            b.Property(a => a.Variant).HasMaxLength(IdMaxLength);
            b.HasIndex(a => new { a.PipelineRunId, a.Type, a.Version, a.Variant, a.ItemIndex }, "ux_artifacts_pipeline_run_id_type_version")
                .IsUnique()
                .AreNullsDistinct(false)
                .HasFilter("release_version_id IS NULL AND scope = 'run'")
                .HasDatabaseName("ux_artifacts_pipeline_run_id_type_version");

            // FR-352: a project-scope (source-of-truth) artifact has one version history per project: no run, no release
            // version. Existing rows are run scope (the column default).
            b.Property(a => a.Scope).HasDefaultValue(ArtifactScope.Run);
            b.HasIndex(a => new { a.ProjectId, a.Type, a.Version }, "ux_artifacts_project_id_type_version_project_scope")
                .IsUnique()
                .HasFilter("scope = 'project'")
                .HasDatabaseName("ux_artifacts_project_id_type_version_project_scope");
            b.HasIndex(a => new { a.ProjectId, a.Type, a.Status });
            b.HasIndex(a => new { a.ProjectId, a.ReleaseVersionId });
            b.HasIndex(a => a.ReleaseVersionId);

            // FR-294: rows of the same project; they go together through the project cascade (NO ACTION, as for versions).
            b.HasOne<PipelineRun>().WithMany().HasForeignKey(a => a.PipelineRunId).OnDelete(DeleteBehavior.NoAction);

            // §8: the run timeline reads by run in time order (FR-300).
            b.HasIndex(a => new { a.PipelineRunId, a.CreatedAt });

            // Kept explicitly: the composite index would otherwise replace the foreign-key index (expand only).
            b.HasIndex(a => a.PipelineRunId);
        });

        builder.Entity<ApprovalGate>(b =>
        {
            b.ToTable("approval_gates");
            b.HasKey(g => g.Id);
            b.Property(g => g.Id).ValueGeneratedNever();

            // FR-271, FR-274: the gate key (EngineGates and a pack's gate keys), the same column as the 0.6.1 enum.
            b.Property(g => g.Type).HasMaxLength(EnumMaxLength);
            // §5: redacted gate payload (variant labels for variant_select).
            b.Property(g => g.Payload).HasColumnType("jsonb");
            b.Property(g => g.DecidedByActor).HasMaxLength(200); // FR-494: app:<clientId>
            b.Property(g => g.DecidedByLabel).HasMaxLength(200); // FR-494: decidedBy
            XminRowVersion(b.Property(g => g.RowVersion));

            b.HasOne<Artifact>().WithMany().HasForeignKey(g => g.ArtifactId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<PipelineRun>().WithMany().HasForeignKey(g => g.PipelineRunId).OnDelete(DeleteBehavior.NoAction);

            // §8: the run timeline reads by run in time order (FR-300).
            b.HasIndex(g => new { g.PipelineRunId, g.CreatedAt });

            // Kept explicitly: the composite index would otherwise replace the foreign-key index (expand only).
            b.HasIndex(g => g.PipelineRunId);

            // At most one pending gate per (project, type) — enforced by the database (§4.2). FR-334: for gates with a
            // release version (the SDLC); a subject-less run's gates are unique per (run, type).
            b.HasIndex(g => new { g.ProjectId, g.Type })
                .IsUnique()
                .HasFilter("status = 'pending' AND release_version_id IS NOT NULL")
                .HasDatabaseName("ux_approval_gates_project_id_type_pending");
            b.HasIndex(g => new { g.PipelineRunId, g.Type }, "ux_approval_gates_pipeline_run_id_type_pending")
                .IsUnique()
                .HasFilter("status = 'pending' AND release_version_id IS NULL")
                .HasDatabaseName("ux_approval_gates_pipeline_run_id_type_pending");
            b.HasIndex(g => new { g.ProjectId, g.Status });
            b.HasIndex(g => new { g.ProjectId, g.ReleaseVersionId });
            b.HasIndex(g => g.ReleaseVersionId);
        });

        ApplyPipelineRuns(builder);
        ApplyRunLog(builder);
        return builder;
    }

    /// <summary>FR-268, FR-297, §5: <c>agent_runs</c> and <c>stage_executions</c>. The host adds the agent run's relationships
    /// to its tables (projects, steps, release versions, LLM connections).</summary>
    private static void ApplyRunLog(ModelBuilder builder)
    {
        builder.Entity<AgentRun>(b =>
        {
            b.ToTable("agent_runs");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();

            // FR-269, FR-274: the agent key, the same column as the 0.6.1 enum.
            b.Property(r => r.Agent).HasMaxLength(EnumMaxLength);

            // D-0.7.0-32: the stage id lives in the existing phase column (same values, no stage_id column).
            b.Property(r => r.Stage).HasColumnName("phase").HasMaxLength(EnumMaxLength).IsRequired();
            b.Property(r => r.Model).HasMaxLength(100).IsRequired();
            b.Property(r => r.PromptVersion).HasMaxLength(50).IsRequired();
            b.Property(r => r.InputArtifacts)
                .HasConversion(InputArtifactsConverter, InputArtifactsComparer)
                .HasColumnType("jsonb")
                .IsRequired();
            b.Property(r => r.Output).HasColumnType("jsonb");
            b.Property(r => r.CostEstimate).HasPrecision(10, 4);
            b.Property(r => r.AgentKey).HasMaxLength(100);
            b.Property(r => r.PresetId).HasMaxLength(100);
            b.Property(r => r.PresetVersion).HasMaxLength(50);
            b.Property(r => r.Packs).HasColumnType("jsonb");
            b.Property(r => r.CatalogVersion).HasColumnType("text");
            b.Property(r => r.ToolCalls).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").IsRequired();

            // FR-297, D-0.7.0-16: additive; rows recorded before 0.7.0 keep a null input and latency.
            b.Property(r => r.Input).HasColumnType("text");
            b.Property(r => r.InputTruncated).HasDefaultValue(false).IsRequired();

            // FR-350, FR-351 (M69): additive and nullable; rows recorded before 0.8.0 have neither.
            b.Property(r => r.ValidatorFindings).HasColumnType("jsonb");
            b.PrimitiveCollection(r => r.FeedbackIds).HasColumnType("uuid[]");

            // FR-355, FR-356 (M70): additive and nullable; a map item's index, a conversation turn and its role.
            b.Property(r => r.TurnRole).HasMaxLength(IdMaxLength);

            // FR-359, §4.73 (M71): additive and nullable; the saved tool loop of a destructive call awaiting its gate.
            b.Property(r => r.ToolLoopState).HasColumnType("jsonb");

            b.HasOne<PipelineRun>().WithMany().HasForeignKey(r => r.PipelineRunId).OnDelete(DeleteBehavior.NoAction);

            // FR-632 (M132): additive and nullable; the run a continuation carries on from.
            b.HasOne<AgentRun>().WithMany().HasForeignKey(r => r.ContinuationOf).OnDelete(DeleteBehavior.SetNull);
            b.HasIndex(r => r.ContinuationOf);

            // §8: the run timeline reads by run in time order (FR-300).
            b.HasIndex(r => new { r.PipelineRunId, r.CreatedAt });

            // Kept explicitly: the composite index would otherwise replace the foreign-key index (expand only).
            b.HasIndex(r => r.PipelineRunId);

            b.HasIndex(r => new { r.ProjectId, r.CreatedAt });
            b.HasIndex(r => new { r.Status, r.CreatedAt });
            b.HasIndex(r => new { r.ProjectId, r.ReleaseVersionId });
            b.HasIndex(r => r.ReleaseVersionId);

            // FR-51 cross-project admin list: ORDER BY created_at DESC, id DESC.
            b.HasIndex(r => new { r.CreatedAt, r.Id }, "ix_agent_runs_created_at_id").IsDescending(true, true);
        });

        builder.Entity<StageExecution>(b =>
        {
            b.ToTable("stage_executions");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.StageId).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(e => e.Outcome).HasMaxLength(EnumMaxLength);
            // FR-343–FR-349, §5: flow constructs (item_index is filled from M70).
            b.Property(e => e.Branch).HasMaxLength(IdMaxLength);
            b.Property(e => e.Variant).HasMaxLength(IdMaxLength);
            b.Property(e => e.VetoFindings).HasColumnType("jsonb");
            b.Property(e => e.OutcomeNotes).HasColumnType("jsonb");
            // FR-354: the follow-up label (followup:<duration>), null for the main flow.
            b.Property(e => e.FollowUp).HasColumnName("followup").HasMaxLength(IdMaxLength);
            b.HasIndex(e => new { e.PipelineRunId, e.StageId, e.Branch, e.ItemIndex });

            // FR-355: a map item execution points at its map stage's own execution. One row per (parent, item) keeps the
            // driver idempotent, and the index serves the done/failed/total counts (grouped by outcome).
            b.HasOne<StageExecution>().WithMany().HasForeignKey(e => e.ParentExecutionId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(e => new { e.ParentExecutionId, e.ItemIndex }, "ux_stage_executions_parent_execution_id_item_index")
                .IsUnique()
                .HasFilter("parent_execution_id IS NOT NULL")
                .HasDatabaseName("ux_stage_executions_parent_execution_id_item_index");

            // A run's timings go with the run (and the run with its project).
            b.HasOne<PipelineRun>().WithMany().HasForeignKey(e => e.PipelineRunId).OnDelete(DeleteBehavior.Cascade);

            // §5: a run's executions in order.
            b.HasIndex(e => new { e.PipelineRunId, e.EnteredAt });
        });
    }

    private static readonly JsonSerializerOptions InputArtifactsJson = new(JsonSerializerDefaults.Web);

    // The same JSON as before the move (camelCase properties: artifactId, type, version).
    private static readonly ValueConverter<IReadOnlyList<InputArtifactRef>, string> InputArtifactsConverter = new(
        v => JsonSerializer.Serialize(v, InputArtifactsJson),
        s => JsonSerializer.Deserialize<List<InputArtifactRef>>(s, InputArtifactsJson) ?? new List<InputArtifactRef>());

    private static readonly ValueComparer<IReadOnlyList<InputArtifactRef>> InputArtifactsComparer = new(
        (a, b) => JsonSerializer.Serialize(a, InputArtifactsJson) == JsonSerializer.Serialize(b, InputArtifactsJson),
        v => JsonSerializer.Serialize(v, InputArtifactsJson).GetHashCode(StringComparison.Ordinal),
        v => JsonSerializer.Deserialize<List<InputArtifactRef>>(JsonSerializer.Serialize(v, InputArtifactsJson), InputArtifactsJson)!);

    /// <summary>FR-277, FR-294, §5: <c>pipeline_definitions</c> and <c>pipeline_runs</c>. The host adds the run's
    /// relationship to its projects table (D-0.7.0-11).</summary>
    private static void ApplyPipelineRuns(ModelBuilder builder)
    {
        builder.Entity<PipelineDefinitionRecord>(b =>
        {
            b.ToTable("pipeline_definitions");
            b.HasKey(d => d.Hash);
            HashColumn(b.Property(d => d.Hash));
            b.Property(d => d.PipelineId).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(d => d.PackId).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(d => d.CanonicalJson).HasColumnType("jsonb").IsRequired();
        });

        builder.Entity<PipelineRun>(b =>
        {
            b.ToTable("pipeline_runs");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.PipelineId).HasMaxLength(IdMaxLength).IsRequired();
            HashColumn(b.Property(r => r.DefinitionHash));
            b.Property(r => r.CurrentStage).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(r => r.PackStatus).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(r => r.Iterations)
                .HasConversion(IterationsConverter, IterationsComparer)
                .HasColumnType("jsonb")
                .IsRequired();
            // FR-352: key → { artifactId, version } of each project-scope artifact pinned at start; '{}' for older rows.
            b.Property(r => r.PinnedArtifacts)
                .HasConversion(PinsConverter, PinsComparer)
                .HasColumnType("jsonb")
                .HasDefaultValueSql("'{}'::jsonb")
                .IsRequired();
            // FR-343–FR-349, §5: revision count (0 for older rows) and a terminal outcome such as vetoed.
            b.Property(r => r.Revisions).HasDefaultValue(0);
            // FR-614 (1.1.0): the SDLC's extra review cycles (0 for older rows and every other pipeline).
            b.Property(r => r.ExtraReviewCycles).HasDefaultValue(0);
            b.Property(r => r.Outcome).HasMaxLength(EnumMaxLength);
            XminRowVersion(b.Property(r => r.RowVersion));

            // FR-277: a run is pinned to a stored definition, which is never deleted.
            b.HasOne<PipelineDefinitionRecord>().WithMany().HasForeignKey(r => r.DefinitionHash).OnDelete(DeleteBehavior.Restrict);

            // D-0.7.0-10: one run per subject (the SDLC's release version) and pipeline. FR-334: only for runs with a
            // subject; subject-less runs are limited by the open-run index below (and concurrency.runs) alone.
            b.HasIndex(r => new { r.PipelineId, r.SubjectId })
                .IsUnique()
                .HasFilter("subject_id IS NOT NULL")
                .HasDatabaseName("ux_pipeline_runs_pipeline_id_subject_id");

            // §5: at most one run per project and pipeline that hasn't ended (final statuses, §4.57), for runs with a
            // subject (the SDLC). FR-331, FR-334: subject-less engine runs apply the rule in code
            // (PipelineRunRules.MayStart, concurrency.runs), under an advisory lock on (project, pipeline).
            b.HasIndex(r => new { r.ProjectId, r.PipelineId })
                .IsUnique()
                .HasFilter("status NOT IN ('completed', 'failed', 'cancelled') AND subject_id IS NOT NULL")
                .HasDatabaseName("ux_pipeline_runs_project_id_pipeline_id_open");

            // The project cascade and per-project lookups (the partial index covers open runs only).
            b.HasIndex(r => r.ProjectId, "ix_pipeline_runs_project_id");
        });

        ApplyTriggers(builder);
    }

    /// <summary>FR-336, FR-337, §5: <c>pipeline_schedules</c>, <c>pipeline_webhooks</c> and <c>webhook_deliveries</c>. The
    /// host adds the schedule's and webhook's relationships to its projects and users tables.</summary>
    private static void ApplyTriggers(ModelBuilder builder)
    {
        builder.Entity<PipelineSchedule>(b =>
        {
            b.ToTable("pipeline_schedules");
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.Property(s => s.PipelineId).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(s => s.Cron).HasMaxLength(100).IsRequired();
            b.Property(s => s.Timezone).HasMaxLength(100).IsRequired();
            b.Property(s => s.Inputs).HasColumnType("jsonb").IsRequired();

            // §5: trigger.fire reads due schedules (WHERE NOT paused AND next_fire_at <= now).
            b.HasIndex(s => s.NextFireAt).HasFilter("NOT paused");

            // The project cascade and per-project lists.
            b.HasIndex(s => s.ProjectId);
        });

        builder.Entity<PipelineWebhook>(b =>
        {
            b.ToTable("pipeline_webhooks");
            b.HasKey(w => w.Id);
            b.Property(w => w.Id).ValueGeneratedNever();
            b.Property(w => w.PipelineId).HasMaxLength(IdMaxLength).IsRequired();

            // Encrypted with ISecretProtector (text: the protected payload's length isn't fixed).
            b.Property(w => w.Secret).HasColumnType("text").IsRequired();
            b.Property(w => w.PreviousSecret).HasColumnType("text");
            XminRowVersion(b.Property(w => w.RowVersion));

            b.HasIndex(w => w.ProjectId);
        });

        builder.Entity<AgentFeedback>(b =>
        {
            b.ToTable("agent_feedback");
            b.HasKey(f => f.Id);
            b.Property(f => f.Id).ValueGeneratedNever();
            b.Property(f => f.PipelineId).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(f => f.AgentKey).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(f => f.Text).HasMaxLength(AgentFeedback.TextMaxLength).IsRequired();

            // FR-351: an entry outlives the run and agent run it came from.
            b.HasOne<PipelineRun>().WithMany().HasForeignKey(f => f.RunId).OnDelete(DeleteBehavior.SetNull);
            b.HasOne<AgentRun>().WithMany().HasForeignKey(f => f.AgentRunId).OnDelete(DeleteBehavior.SetNull);

            // §5, §4.75: injection reads an agent key's entries newest first.
            b.HasIndex(f => new { f.ProjectId, f.PipelineId, f.AgentKey, f.CreatedAt })
                .IsDescending(false, false, false, true);
            b.HasIndex(f => f.RunId);
            b.HasIndex(f => f.AgentRunId);
        });

        builder.Entity<OutcomeScore>(b =>
        {
            b.ToTable("outcome_scores", t => t.HasCheckConstraint(
                "ck_outcome_scores_one_target",
                "(agent_run_id IS NULL) <> (artifact_id IS NULL)"));
            b.HasKey(o => o.Id);
            b.Property(o => o.Id).ValueGeneratedNever();
            b.Property(o => o.Metric).HasMaxLength(IdMaxLength).IsRequired();
            b.Property(o => o.Source).HasMaxLength(200).IsRequired();

            // FR-353: scores go with their run; a target is never deleted on its own (it goes with the run's project).
            b.HasOne<PipelineRun>().WithMany().HasForeignKey(o => o.PipelineRunId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<AgentRun>().WithMany().HasForeignKey(o => o.AgentRunId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<Artifact>().WithMany().HasForeignKey(o => o.ArtifactId).OnDelete(DeleteBehavior.NoAction);

            // FR-353: listed per run and target.
            b.HasIndex(o => new { o.PipelineRunId, o.ObservedAt });
            b.HasIndex(o => o.PipelineRunId);
            b.HasIndex(o => o.ArtifactId);

            // FR-353, FR-298: the prompt comparison's mean per metric joins agent_runs (agent key, prompt version) on
            // agent_run_id and groups by metric.
            b.HasIndex(o => new { o.AgentRunId, o.Metric });

            // FR-374, §5 (0.9.0): a later record of a declared metric supersedes the earlier.
            b.Property(o => o.MetricDeclared).HasDefaultValue(false).IsRequired();
            b.Property(o => o.Note).HasMaxLength(Tevrin.Engine.Domain.Outcomes.DeclaredOutcomeRules.NoteMaxLength);

            // FR-396 (0.9.0): one current declared score per run, metric and fan-out branch. The unique index is on an
            // expression, (pipeline_run_id, metric, coalesce(branch, '')) where metric_declared and superseded_at is null,
            // which EF can't model: the baseline migration (Baseline.PortedSql) creates it as SQL
            // (ux_outcome_scores_run_metric_branch_current), so it isn't declared here.
            b.Property(o => o.Branch).HasMaxLength(Tevrin.Engine.Domain.Outcomes.DeclaredOutcomeTargets.BranchMaxLength);
        });

        builder.Entity<WebhookDelivery>(b =>
        {
            b.ToTable("webhook_deliveries");
            // FR-337, §4.72: a delivery id is unique per webhook; an older row of the same pair is reused (upsert).
            b.HasKey(d => new { d.WebhookId, d.DeliveryId });
            b.Property(d => d.Status).HasMaxLength(EnumMaxLength).IsRequired();

            // A webhook's deliveries go with it; a delivery outlives a deleted run only as a log line.
            b.HasOne<PipelineWebhook>().WithMany().HasForeignKey(d => d.WebhookId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PipelineRun>().WithMany().HasForeignKey(d => d.RunId).OnDelete(DeleteBehavior.SetNull);

            // §5: the 30-day retention purge reads by time.
            b.HasIndex(d => d.ReceivedAt);
            b.HasIndex(d => d.RunId);
        });
    }

    private static readonly JsonSerializerOptions IterationsJson = new();

    private static readonly ValueConverter<IReadOnlyDictionary<string, int>, string> IterationsConverter = new(
        v => SerializeIterations(v),
        s => DeserializeIterations(s));

    private static readonly ValueComparer<IReadOnlyDictionary<string, int>> IterationsComparer = new(
        (a, b) => SerializeIterations(a!) == SerializeIterations(b!),
        v => SerializeIterations(v).GetHashCode(StringComparison.Ordinal),
        v => DeserializeIterations(SerializeIterations(v)));

    private static string SerializeIterations(IReadOnlyDictionary<string, int> iterations) =>
        JsonSerializer.Serialize(
            new SortedDictionary<string, int>(iterations.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal), StringComparer.Ordinal),
            IterationsJson);

    private static Dictionary<string, int> DeserializeIterations(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, int>>(json, IterationsJson) is { } parsed
            ? new Dictionary<string, int>(parsed, StringComparer.Ordinal)
            : new Dictionary<string, int>(StringComparer.Ordinal);

    private static readonly JsonSerializerOptions PinsJson = new(JsonSerializerDefaults.Web);

    private static readonly ValueConverter<IReadOnlyDictionary<string, PinnedArtifact>, string> PinsConverter = new(
        v => SerializePins(v),
        s => DeserializePins(s));

    private static readonly ValueComparer<IReadOnlyDictionary<string, PinnedArtifact>> PinsComparer = new(
        (a, b) => SerializePins(a!) == SerializePins(b!),
        v => SerializePins(v).GetHashCode(StringComparison.Ordinal),
        v => DeserializePins(SerializePins(v)));

    private static string SerializePins(IReadOnlyDictionary<string, PinnedArtifact> pins) =>
        JsonSerializer.Serialize(
            new SortedDictionary<string, PinnedArtifact>(pins.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal), StringComparer.Ordinal),
            PinsJson);

    private static Dictionary<string, PinnedArtifact> DeserializePins(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, PinnedArtifact>>(json, PinsJson) is { } parsed
            ? new Dictionary<string, PinnedArtifact>(parsed, StringComparer.Ordinal)
            : new Dictionary<string, PinnedArtifact>(StringComparer.Ordinal);

    /// <summary>A definition hash: SHA-256, lower-case hex, <c>character(64)</c>.</summary>
    private static void HashColumn(PropertyBuilder<string> property) =>
        property.HasMaxLength(64).IsFixedLength().IsRequired();

    /// <summary>Maps the property to PostgreSQL's <c>xmin</c> system column as an optimistic concurrency token (no physical
    /// column is created).</summary>
    private static void XminRowVersion(PropertyBuilder<uint> property) =>
        property.HasColumnName("xmin").HasColumnType("xid").IsRowVersion();

    private static void MapEnum<TEnum>(ModelConfigurationBuilder configurationBuilder)
        where TEnum : struct, Enum =>
        configurationBuilder.Properties<TEnum>()
            .HaveConversion<EnumWireConverter<TEnum>>()
            .HaveMaxLength(EnumMaxLength);
}

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Review;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Infrastructure.Persistence;

/// <summary>The Tevrin database (PostgreSQL, snake_case names, plural table names). Entities are configured with
/// <see cref="IEntityTypeConfiguration{TEntity}"/> classes in this assembly; Identity tables are renamed to
/// <c>users</c>, <c>roles</c>, <c>user_claims</c>, … in <see cref="OnModelCreating"/>.</summary>
public sealed class TevrinDbContext(DbContextOptions<TevrinDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IEngineDbContext
{
    /// <summary>Max length of enum wire-value columns (the engine's, D-0.7.0-12).</summary>
    public const int EnumMaxLength = TevrinEngineModel.EnumMaxLength;

    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMembership> ProjectMembers => Set<ProjectMembership>();

    /// <summary>§5 <c>packs</c> (1.0.0): the packs engine and app projects run.</summary>
    public DbSet<PackRecord> Packs => Set<PackRecord>();

    /// <summary>FR-453 <c>pack_agents</c> (1.0.0, PR 3): a user pack's agents.</summary>
    public DbSet<PackAgent> PackAgents => Set<PackAgent>();

    /// <summary>FR-454 <c>pack_artifact_templates</c>.</summary>
    public DbSet<PackArtifactTemplate> PackArtifactTemplates => Set<PackArtifactTemplate>();

    /// <summary>FR-455 <c>pack_tools</c>.</summary>
    public DbSet<PackTool> PackTools => Set<PackTool>();

    /// <summary>FR-455 <c>pack_secrets</c> (values encrypted, never returned).</summary>
    public DbSet<PackSecret> PackSecrets => Set<PackSecret>();

    /// <summary>FR-513 <c>pack_rules</c> (PR 4).</summary>
    public DbSet<PackRule> PackRules => Set<PackRule>();

    /// <summary>FR-458 <c>pack_flows</c>.</summary>
    public DbSet<PackFlow> PackFlows => Set<PackFlow>();

    /// <summary>FR-459 <c>pack_pipelines</c>.</summary>
    public DbSet<PackPipeline> PackPipelines => Set<PackPipeline>();

    /// <summary>FR-463 <c>pack_versions</c>: immutable snapshots (only <c>state</c> changes).</summary>
    public DbSet<PackVersion> PackVersions => Set<PackVersion>();

    /// <summary>FR-480 (1.0.0, M101): a pack's listing (one per pack).</summary>
    public DbSet<PackListing> PackListings => Set<PackListing>();

    /// <summary>FR-482 (1.0.0, M101): a private listing's invited email addresses.</summary>
    public DbSet<PackInvite> PackInvites => Set<PackInvite>();

    /// <summary>FR-482 (1.0.0, M101): the invite notices queued, one per (pack, address) ever.</summary>
    public DbSet<PackInviteNotice> PackInviteNotices => Set<PackInviteNotice>();

    /// <summary>FR-483 (1.0.0, M101): email verification links (hashed tokens).</summary>
    public DbSet<EmailVerificationLink> EmailVerificationLinks => Set<EmailVerificationLink>();

    /// <summary>FR-444 <c>engine_project_moves</c>.</summary>
    public DbSet<EngineProjectMove> EngineProjectMoves => Set<EngineProjectMove>();

    /// <summary>FR-472 (1.0.0): developer apps.</summary>
    public DbSet<DeveloperApp> DeveloperApps => Set<DeveloperApp>();

    /// <summary>FR-475 (1.0.0): initial access tokens for dynamic client registration (hashes only).</summary>
    public DbSet<InitialAccessToken> InitialAccessTokens => Set<InitialAccessToken>();

    /// <summary>FR-486, FR-487 (1.0.0, M102): apps' grants for packs (§4.109).</summary>
    public DbSet<AppPackAccess> AppPackAccess => Set<AppPackAccess>();

    /// <summary>FR-523 (1.0.0, M102): apps' own values for packs' secrets (encrypted, never returned).</summary>
    public DbSet<AppPackSecret> AppPackSecrets => Set<AppPackSecret>();

    public DbSet<AppWorkspace> AppWorkspaces => Set<AppWorkspace>();

    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();

    /// <summary>FR-498 (1.0.0, M104): apps' webhooks and their deliveries.</summary>
    public DbSet<AppWebhook> AppWebhooks => Set<AppWebhook>();

    public DbSet<AppWebhookDelivery> AppWebhookDeliveries => Set<AppWebhookDelivery>();

    public DbSet<ProjectGitSettings> ProjectGitSettings => Set<ProjectGitSettings>();

    public DbSet<ProjectLlmSettings> ProjectLlmSettings => Set<ProjectLlmSettings>();

    /// <summary>FR-607 (1.1.0): connections for providers other than a project's default one.</summary>
    public DbSet<ProjectLlmConnection> ProjectLlmConnections => Set<ProjectLlmConnection>();

    public DbSet<ProjectNotificationSettings> ProjectNotificationSettings => Set<ProjectNotificationSettings>();

    public DbSet<LlmCredential> LlmCredentials => Set<LlmCredential>();

    public DbSet<GitHubApp> GitHubApps => Set<GitHubApp>();

    public DbSet<GitHubConnection> GitHubConnections => Set<GitHubConnection>();

    public DbSet<GitHostInstance> GitHostInstances => Set<GitHostInstance>();

    public DbSet<UserExternalLogin> UserExternalLogins => Set<UserExternalLogin>();

    public DbSet<GitConnection> GitConnections => Set<GitConnection>();

    public DbSet<PlatformConnection> PlatformConnections => Set<PlatformConnection>();

    public DbSet<DeploymentTarget> DeploymentTargets => Set<DeploymentTarget>();

    public DbSet<DeploymentGroup> DeploymentGroups => Set<DeploymentGroup>();

    public DbSet<DeploymentEnvVar> DeploymentEnvVars => Set<DeploymentEnvVar>();

    public DbSet<Deployment> Deployments => Set<Deployment>();

    public DbSet<ManagedDatabase> ManagedDatabases => Set<ManagedDatabase>();

    public DbSet<DatabaseMigrationRun> DatabaseMigrationRuns => Set<DatabaseMigrationRun>();

    public DbSet<TrackerImport> TrackerImports => Set<TrackerImport>();

    public DbSet<Artifact> Artifacts => Set<Artifact>();

    public DbSet<ApprovalGate> ApprovalGates => Set<ApprovalGate>();

    public DbSet<PipelineSchedule> PipelineSchedules => Set<PipelineSchedule>();

    public DbSet<PipelineWebhook> PipelineWebhooks => Set<PipelineWebhook>();

    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    public DbSet<AgentFeedback> AgentFeedback => Set<AgentFeedback>();

    public DbSet<OutcomeScore> OutcomeScores => Set<OutcomeScore>();

    public DbSet<ExecutionStep> ExecutionSteps => Set<ExecutionStep>();

    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();

    public DbSet<StateTransition> StateTransitions => Set<StateTransition>();

    public DbSet<ComplianceReport> ComplianceReports => Set<ComplianceReport>();

    public DbSet<RollbackEvent> RollbackEvents => Set<RollbackEvent>();

    public DbSet<Release> Releases => Set<Release>();

    public DbSet<ReleaseVersion> ReleaseVersions => Set<ReleaseVersion>();

    public DbSet<ExecutionStepAttempt> ExecutionStepAttempts => Set<ExecutionStepAttempt>();

    public DbSet<BuildCheck> BuildChecks => Set<BuildCheck>();

    public DbSet<AuditEvent> Events => Set<AuditEvent>();

    public DbSet<Job> Jobs => Set<Job>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();

    public DbSet<ApprovalLink> ApprovalLinks => Set<ApprovalLink>();

    public DbSet<PipelineDefinitionRecord> PipelineDefinitions => Set<PipelineDefinitionRecord>();

    public DbSet<PipelineRun> PipelineRuns => Set<PipelineRun>();

    public DbSet<StageExecution> StageExecutions => Set<StageExecution>();

    public DbSet<UserNotificationPreferences> UserNotificationPreferences => Set<UserNotificationPreferences>();

    /// <summary>FR-590 (1.1.0): theme, timeline verbosity and time zone per user.</summary>
    public DbSet<UserPreferences> UserPreferences => Set<UserPreferences>();

    /// <summary>FR-589 (1.1.0): profile pictures (reached through <c>IAvatarStore</c>).</summary>
    public DbSet<UserAvatar> UserAvatars => Set<UserAvatar>();

    /// <summary>FR-591 (1.1.0): a user's notification choices that differ from §4.142's defaults.</summary>
    public DbSet<UserNotificationRule> UserNotificationRules => Set<UserNotificationRule>();

    /// <summary>FR-592 (1.1.0): personal notification channels (at most 5 per user).</summary>
    public DbSet<UserNotificationChannel> UserNotificationChannels => Set<UserNotificationChannel>();

    /// <summary>FR-534 (1.0.0): the auth host's Data Protection key ring (<c>tevrin-auth</c>); read and written by <c>auth</c> only.</summary>
    public DbSet<AuthDataProtectionKey> AuthDataProtectionKeys => Set<AuthDataProtectionKey>();

    /// <summary>FR-537, §4.125 (1.0.0, M109): Git-host sign-ins handed from <c>api</c> to <c>auth</c> (hashes only).</summary>
    public DbSet<SignInTicket> SignInTickets => Set<SignInTicket>();

    /// <summary>FR-532, FR-537 (1.0.0, M109): the "Continue with …" buttons on <c>auth</c>'s Sign in page; written by <c>api</c>.</summary>
    public DbSet<SignInProvider> SignInProviders => Set<SignInProvider>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // Every stored enum is a snake_case string (CLAUDE.md Conventions → Data). The engine maps its own enums
        // (approval mode, artifact, gate, agent run, job and notification statuses, LLM provider; FR-262).
        configurationBuilder.ApplyTevrinEngineConventions();
        MapEnum<SystemRole>(configurationBuilder);
        MapEnum<ProjectRole>(configurationBuilder);
        MapEnum<Phase>(configurationBuilder);
        MapEnum<ProjectStatus>(configurationBuilder);
        MapEnum<Engine.Domain.Pipelines.ProjectKind>(configurationBuilder);
        MapEnum<PackKind>(configurationBuilder);
        MapEnum<Engine.Domain.Packs.UserPackArtifactFormat>(configurationBuilder);
        MapEnum<PackSecretProvider>(configurationBuilder);
        MapEnum<DeveloperAppStatus>(configurationBuilder);
        MapEnum<AppPackAccessState>(configurationBuilder);
        MapEnum<AppWebhookDeliveryStatus>(configurationBuilder);
        MapEnum<Engine.Domain.Packs.UserPackFlowKind>(configurationBuilder);
        MapEnum<Engine.Domain.Packs.UserPackPipelineMode>(configurationBuilder);
        MapEnum<Engine.Domain.Packs.UserPackRuleType>(configurationBuilder);
        MapEnum<PackVersionState>(configurationBuilder);
        MapEnum<PackListingVisibility>(configurationBuilder);
        MapEnum<PackListingStatus>(configurationBuilder);
        MapEnum<Engine.Domain.Pipelines.ArtifactApproval>(configurationBuilder);
        MapEnum<Engine.Domain.Pipelines.CascadeMode>(configurationBuilder);
        MapEnum<Engine.Domain.Pipelines.ToolTier>(configurationBuilder);
        MapEnum<StepStatus>(configurationBuilder);
        MapEnum<StepOrigin>(configurationBuilder);
        MapEnum<BuildCheckStatus>(configurationBuilder);
        MapEnum<BuildCheckEndReason>(configurationBuilder);
        MapEnum<LlmCredentialStatus>(configurationBuilder);
        MapEnum<GitProvider>(configurationBuilder);
        MapEnum<StackSource>(configurationBuilder);
        MapEnum<DeploymentGroupStatus>(configurationBuilder);
        MapEnum<GitHubOwnerType>(configurationBuilder);
        MapEnum<GitHubConnectionStatus>(configurationBuilder);
        MapEnum<GitHostKind>(configurationBuilder);
        MapEnum<ExternalLoginProvider>(configurationBuilder);
        MapEnum<GitConnectionAuthKind>(configurationBuilder);
        MapEnum<GitConnectionStatus>(configurationBuilder);
        MapEnum<PlatformProvider>(configurationBuilder);
        MapEnum<PlatformConnectionStatus>(configurationBuilder);
        MapEnum<DeploymentProvider>(configurationBuilder);
        MapEnum<DeploymentEnvironment>(configurationBuilder);
        MapEnum<DeploymentComponent>(configurationBuilder);
        MapEnum<DeploymentTargetStatus>(configurationBuilder);
        MapEnum<DeploymentKind>(configurationBuilder);
        MapEnum<DeploymentEnvSource>(configurationBuilder);
        MapEnum<DeploymentStatus>(configurationBuilder);
        MapEnum<DeploymentTrigger>(configurationBuilder);
        MapEnum<ManagedDatabaseProvider>(configurationBuilder);
        MapEnum<ManagedDatabaseStatus>(configurationBuilder);
        MapEnum<MigrationRunStatus>(configurationBuilder);
        MapEnum<DriftLevel>(configurationBuilder);
        MapEnum<ReviewDecision>(configurationBuilder);
        MapEnum<EscalationReason>(configurationBuilder);
        MapEnum<ReleaseStatus>(configurationBuilder);
        MapEnum<ReleaseVersionStatus>(configurationBuilder);
        MapEnum<MergeStrategy>(configurationBuilder);
        MapEnum<StepAttemptOutcome>(configurationBuilder);
        MapEnum<NotificationType>(configurationBuilder);
        MapEnum<Domain.Trackers.TrackerProvider>(configurationBuilder);
        MapEnum<Domain.Trackers.TrackerImportStatus>(configurationBuilder);
        MapEnum<Domain.Accounts.ThemePreference>(configurationBuilder);
        MapEnum<Domain.Accounts.TimelineVerbosity>(configurationBuilder);
        MapEnum<NotificationRuleEvent>(configurationBuilder);
        MapEnum<EmailDelivery>(configurationBuilder);
        MapEnum<NotificationChannelType>(configurationBuilder);

        // UTC timestamptz everywhere.
        configurationBuilder.Properties<DateTimeOffset>().HaveColumnType("timestamp with time zone");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);

        builder.HasPostgresExtension("citext");

        // Rename the Identity principal tables first so dependent FK names use the final table names.
        builder.Entity<AppUser>().ToTable("users");
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");

        // D-0.7.0-12: the engine's tables first (Tevrin.Engine.Runtime), then this assembly's configurations, which add
        // their relationships to Tevrin tables (projects, users, gates).
        builder.ApplyTevrinEngineModel();
        builder.ApplyConfigurationsFromAssembly(typeof(TevrinDbContext).Assembly);

        // FR-471 (1.0.0): the OpenIddict store (Guid keys, openiddict_* tables), served by the auth host.
        builder.UseTevrinOpenIddict();
    }

    private static void MapEnum<TEnum>(ModelConfigurationBuilder configurationBuilder)
        where TEnum : struct, Enum =>
        configurationBuilder.Properties<TEnum>()
            .HaveConversion<EnumWireConverter<TEnum>>()
            .HaveMaxLength(EnumMaxLength);
}

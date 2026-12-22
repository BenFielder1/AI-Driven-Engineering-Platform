using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Api.Features.Projects;

/// <summary>Entity → DTO mapping for the projects feature. Secrets only ever become set / not set flags.</summary>
internal static class ProjectMapping
{
    /// <param name="p">The project.</param>
    /// <param name="state">FR-614: its lifecycle fields (a Build project's from its run).</param>
    /// <param name="myRole">The caller's project role.</param>
    /// <param name="preset">The retired preset the current release version was migrated from (history, FR-129).</param>
    /// <param name="deploymentsEnabled">FR-88: the project has deployment settings.</param>
    /// <param name="previewMigrationsEnabled">FR-147, §4.21: a preview rollout has a migration step, even with no target.</param>
    /// <param name="pack">FR-440: the pack an engine or app project runs (<c>null</c> for SDLC projects).</param>
    public static ProjectDto ToDto(
        Project p, ProjectLifecycle state, ProjectRole? myRole, Stack.ProjectPresetRef preset, bool deploymentsEnabled, bool previewMigrationsEnabled, ProjectPackDto? pack = null) => new(
        p.Id,
        p.Name,
        p.Slug,
        p.Idea,
        state.Phase,
        state.Status,
        state.Checkpoint,
        p.CurrentReleaseVersionId,
        p.ReleasedVersion,
        p.DevelopmentVersion,
        state.ApprovalMode,
        p.ComplianceThreshold,
        p.MaxFilesPerStep,
        p.MaxReviewCycles,
        p.MaxBuildFixAttempts,
        p.TokenBudget,
        p.TokensUsed,
        p.ExecutionPaused,
        myRole,
        p.CreatedAt,
        p.UpdatedAt,
        preset.PresetId,
        preset.PresetName,
        preset.PresetVersion,
        deploymentsEnabled,
        [.. p.StackPacks],
        previewMigrationsEnabled)
        {
            Kind = p.Kind,
            Description = p.Description,
            Pack = pack,
            MaxStepToolCalls = p.MaxStepToolCalls,
            MaxParallelSteps = p.MaxParallelSteps,
            MovedTo = [], // FR-444: GET and PATCH /api/projects/{id} fill it (ProjectMoves)
        };

    /// <summary>FR-440: the pack row as the project DTOs show it.</summary>
    public static ProjectPackDto ToDto(PackRecord pack) => new(pack.Id, pack.Kind, pack.Slug, pack.Title);

    /// <param name="s">The project's Git settings.</param>
    /// <param name="branchName">The working branch of the project's current release version (§4.10), if recorded.</param>
    /// <param name="appInstalledOnRepo">FR-83: whether the App can access a PAT project's repo (<c>null</c>: unknown).</param>
    /// <param name="canSwitchToApp">FR-83: the App can access the repo and the caller is an Owner.</param>
    /// <param name="mergeStrategy">FR-65: the project's merge strategy.</param>
    /// <param name="tagPrefix">§4.10: the project's tag prefix.</param>
    public static GitSettingsDto ToDto(
        ProjectGitSettings s, string? branchName, MergeStrategy mergeStrategy, string tagPrefix, bool? appInstalledOnRepo = null, bool canSwitchToApp = false) =>
        new GitSettingsDto(
            s.Provider,
            s.RepoUrl,
            s.DefaultBranch,
            branchName,
            s.TokenEncrypted is not null,
            s.Provider,
            s.InstallationId,
            s.RepoId,
            s.RepoFullName,
            appInstalledOnRepo,
            canSwitchToApp,
            mergeStrategy,
            tagPrefix)
        {
            RepoWebUrl = ProjectSettingsRules.RepoWebUrl(s.Provider, s.RepoUrl, s.RepoFullName),
            ExternalRepoId = s.ExternalRepoId,
            CommitCreditEnabled = s.CommitCreditEnabled,
        };

    public static NotificationSettingsDto ToDto(ProjectNotificationSettings s) =>
        new([.. s.Channels.Select(ToDto)]);

    /// <summary>Slack/Teams targets are already stored masked; masking again also covers rows saved before the URL
    /// became a secret.</summary>
    public static NotificationChannelDto ToDto(NotificationChannelConfig c) => new(
        c.Id,
        c.Type,
        ProjectSettingsRules.UrlIsSecret(c.Type) ? ProjectSettingsRules.MaskUrl(c.Target) : c.Target,
        c.SecretEncrypted is not null,
        [.. c.Events.Select(e => EnumStrings.TryParse<NotificationEvent>(e, out var value) ? (NotificationEvent?)value : null)
            .OfType<NotificationEvent>()]);

    /// <summary>Stored map (agent wire name → model) → DTO.</summary>
    public static AgentModelsDto ToAgentModels(IReadOnlyDictionary<string, string> models)
    {
        string? Get(string agent) => models.TryGetValue(agent, out var model) ? model : null;
        return new AgentModelsDto
        {
            IdeaRefinement = Get(SdlcAgents.IdeaRefinement),
            SpecGenerator = Get(SdlcAgents.SpecGenerator),
            PlanGenerator = Get(SdlcAgents.PlanGenerator),
            CodeGenerator = Get(SdlcAgents.CodeGenerator),
            CodeReview = Get(SdlcAgents.CodeReview),
            StackAnalyst = Get(SdlcAgents.StackAnalyst),
        };
    }

    /// <summary>DTO → (agent, sent value) pairs, including blank values so they can be rejected.</summary>
    public static IReadOnlyList<(string Agent, string FieldName, string? Model)> FromAgentModels(AgentModelsDto dto) =>
    [
        (SdlcAgents.IdeaRefinement, "ideaRefinement", dto.IdeaRefinement),
        (SdlcAgents.SpecGenerator, "specGenerator", dto.SpecGenerator),
        (SdlcAgents.PlanGenerator, "planGenerator", dto.PlanGenerator),
        (SdlcAgents.CodeGenerator, "codeGenerator", dto.CodeGenerator),
        (SdlcAgents.CodeReview, "codeReview", dto.CodeReview),
        (SdlcAgents.StackAnalyst, "stackAnalyst", dto.StackAnalyst),
    ];
}

/// <summary>Combines validation results into one <c>VALIDATION</c> error listing every problem.</summary>
internal static class Validation
{
    public static Result Combine(params Result[] results)
    {
        var failures = results.Where(r => r.IsFailure).Select(r => r.Error!).ToList();
        return failures.Count switch
        {
            0 => Result.Success(),
            1 => Result.Failure(failures[0]),
            _ => Result.Failure(new DomainError(ErrorCodes.Validation, "One or more fields are invalid.")
            {
                Details = [.. failures.SelectMany(f => f.Details)],
            }),
        };
    }
}

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// FR-614: a project row read back with its lifecycle state, which lives on the project's current SDLC run. The state reads
/// keep the names the 1.0.0 columns had, so the tests' assertions are unchanged. Every other member is the row's.
/// </summary>
public sealed record ProjectView(Project Row, BuildState? Build)
{
    public Phase CurrentPhase => Build?.Phase ?? LifecycleState.Initial.Phase;

    public ProjectStatus Status => Build?.Status ?? LifecycleState.Initial.Status;

    public int Checkpoint => Build?.Checkpoint ?? LifecycleState.Initial.Version;

    public ApprovalMode ApprovalMode => Build?.ApprovalMode ?? Row.DefaultApprovalMode ?? ProjectDefaults.Mode;

    public int ReviewCycle => Build?.ReviewCycle ?? 0;

    public int ExtraReviewCycles => Build?.ExtraReviewCycles ?? 0;

    public Guid Id => Row.Id;
    public string Name => Row.Name;
    public string Slug => Row.Slug;
    public string Idea => Row.Idea;
    public ProjectKind Kind => Row.Kind;
    public string? Description => Row.Description;
    public Guid? PackId => Row.PackId;
    public Guid? CurrentReleaseVersionId => Row.CurrentReleaseVersionId;
    public string? ReleasedVersion => Row.ReleasedVersion;
    public string? DevelopmentVersion => Row.DevelopmentVersion;
    public MergeStrategy MergeStrategy => Row.MergeStrategy;
    public string TagPrefix => Row.TagPrefix;
    public IReadOnlyList<string> StackPacks => Row.StackPacks;
    public ApprovalMode? DefaultApprovalMode => Row.DefaultApprovalMode;
    public decimal ComplianceThreshold => Row.ComplianceThreshold;
    public int MaxFilesPerStep => Row.MaxFilesPerStep;
    public int MaxReviewCycles => Row.MaxReviewCycles;
    public int MaxBuildFixAttempts => Row.MaxBuildFixAttempts;
    public long? TokenBudget => Row.TokenBudget;
    public long TokensUsed => Row.TokensUsed;
    public bool ExecutionPaused => Row.ExecutionPaused;
    public DateTimeOffset? LastRollbackAt => Row.LastRollbackAt;
    public DateTimeOffset CreatedAt => Row.CreatedAt;
    public DateTimeOffset UpdatedAt => Row.UpdatedAt;
    public uint RowVersion => Row.RowVersion;
}

/// <summary>FR-614: seeds a Build project's state on its current run, as the lifecycle writes it.</summary>
public static class BuildStateSeed
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The project with its state (read without tracking).</summary>
    public static async Task<ProjectView> ViewAsync(TevrinDbContext db, Guid projectId)
    {
        ArgumentNullException.ThrowIfNull(db);
        var row = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Projects), p => p.Id == projectId, Ct);
        return new ProjectView(row, await db.ReadStateAsync(projectId, Ct));
    }

    /// <summary>
    /// Changes the project's run: <paramref name="change"/> gets the tracked state and the run's pinned definition (for
    /// <see cref="BuildState.MoveTo"/>), then the run is saved.
    /// </summary>
    public static Task UpdateAsync(WebApplicationFactory<Program> factory, Guid projectId, Action<BuildState, PipelineDefinition> change)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(change);
        var lifecycle = factory.Services.GetRequiredService<Tevrin.Api.Pipelines.SdlcLifecycle>();
        return ProjectApi.WithDbAsync(factory, async db =>
        {
            var build = await db.FindStateAsync(projectId, Ct)
                ?? throw new InvalidOperationException($"Project {projectId} has no pipeline run.");
            change(build, lifecycle.DefinitionOf(build.Run));
            await db.SaveChangesAsync(Ct);
        });
    }

    /// <summary>Starts the run of a project added in <paramref name="db"/>'s unit of work (saved by the caller), at <paramref name="state"/>.</summary>
    public static Task<BuildState> StartAsync(
        WebApplicationFactory<Program> factory, TevrinDbContext db, Guid projectId, Guid versionId, LifecycleState state, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var sdlc = SdlcRunDefinition.Current(factory.Services.GetRequiredService<Tevrin.Engine.Runtime.Pipelines.PipelineRegistryHost>());
        return BuildRuns.StartAsync(db, sdlc, projectId, versionId, projectAdded: true, state, ProjectDefaults.Mode, at, Ct);
    }

    /// <summary>Moves the project's run in <paramref name="db"/>'s unit of work (saved by the caller) to <paramref name="state"/>.</summary>
    public static async Task<BuildState> MoveAsync(WebApplicationFactory<Program> factory, TevrinDbContext db, Guid projectId, LifecycleState state)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var lifecycle = factory.Services.GetRequiredService<Tevrin.Api.Pipelines.SdlcLifecycle>();
        var build = await db.FindStateAsync(projectId, Ct) ?? throw new InvalidOperationException($"Project {projectId} has no pipeline run.");
        build.MoveTo(state, lifecycle.DefinitionOf(build.Run), DateTimeOffset.UtcNow);
        return build;
    }

    /// <summary>Moves the project's run to <paramref name="phase"/> with <paramref name="status"/> (or the phase's) at
    /// <paramref name="checkpoint"/> (or the run's).</summary>
    public static Task MoveAsync(WebApplicationFactory<Program> factory, Guid projectId, Phase phase, ProjectStatus? status = null, int? checkpoint = null) =>
        UpdateAsync(factory, projectId, (build, definition) => build.MoveTo(
            new LifecycleState(phase, status ?? SdlcStages.StatusFor(definition, phase), checkpoint ?? build.Checkpoint), definition, DateTimeOffset.UtcNow));
}

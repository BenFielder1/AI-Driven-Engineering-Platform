using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-614: the lifecycle fields the project DTOs keep (phase, status, checkpoint, approval mode, review counts). A Build
/// project's come from its current pipeline run (<see cref="BuildState"/>). An engine or app project has no SDLC run: it
/// shows the values its row always had (refinement, active, checkpoint 1, no review) and its default approval mode.
/// </summary>
internal sealed record ProjectLifecycle(
    Phase Phase, ProjectStatus Status, int Checkpoint, ApprovalMode ApprovalMode, int ReviewCycle, int ExtraReviewCycles)
{
    public static ProjectLifecycle Of(BuildState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(state.Phase, state.Status, state.Checkpoint, state.ApprovalMode, state.ReviewCycle, state.ExtraReviewCycles);
    }

    /// <summary>A project without an SDLC run: an engine or app project (or a Build project the start-up check reports).</summary>
    public static ProjectLifecycle WithoutRun(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return new(
            LifecycleState.Initial.Phase,
            LifecycleState.Initial.Status,
            LifecycleState.Initial.Version,
            project.DefaultApprovalMode ?? ProjectDefaults.Mode,
            0,
            0);
    }

    /// <summary>The project's lifecycle fields, read without tracking.</summary>
    public static async Task<ProjectLifecycle> ReadAsync(TevrinDbContext db, Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(project);
        return project.Kind == ProjectKind.Sdlc && await db.ReadStateAsync(project.Id, cancellationToken) is { } state
            ? Of(state)
            : WithoutRun(project);
    }
}

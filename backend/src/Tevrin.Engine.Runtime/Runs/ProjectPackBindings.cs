using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-443 (1.0.0): projects belong to the host (D-0.7.0-11), so the host says what kind each one is and which pack it is
/// bound to. Run starts (the start endpoint, schedule fires and webhook calls) and trigger creation check the kind rule
/// (<see cref="ProjectKindRules"/>) through it. A host that registers none runs every pipeline on every project (the
/// engine's own tests).
/// </summary>
public interface IProjectPackBindings
{
    /// <summary>The id of the host's SDLC pack, whose pipelines run only on SDLC projects.</summary>
    string SdlcPackId { get; }

    /// <summary>The project's kind and pack; <c>null</c> when the project doesn't exist.</summary>
    Task<ProjectPackBinding?> FindAsync(Guid projectId, CancellationToken cancellationToken);
}

/// <summary>FR-443: the kind rule for a pipeline about to start, or a trigger about to be created, on a project.</summary>
public static class ProjectKindCheck
{
    /// <summary>
    /// <c>null</c> when <paramref name="loaded"/> may run on <paramref name="projectId"/> (or the host registers no
    /// bindings, or the project is gone: the caller's own checks answer that); else <c>PROJECT_KIND_MISMATCH</c>.
    /// </summary>
    public static async Task<DomainError?> CheckAsync(
        IProjectPackBindings? bindings, Guid projectId, LoadedPipelineDefinition loaded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        if (bindings is null || await bindings.FindAsync(projectId, cancellationToken) is not { } project)
        {
            return null;
        }

        return ProjectKindRules.Check(project, loaded.PackId, bindings.SdlcPackId);
    }
}

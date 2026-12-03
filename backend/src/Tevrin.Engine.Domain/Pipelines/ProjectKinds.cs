using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-440, §4.101 (1.0.0): what a project is for. Stored as its snake_case wire value (<c>sdlc</c>, <c>engine</c>,
/// <c>app</c>); a project's kind never changes.
/// </summary>
public enum ProjectKind
{
    /// <summary>Created by the new-project wizard; runs the SDLC pipeline only.</summary>
    Sdlc = 0,

    /// <summary>Created by <c>POST /api/engine-projects</c>; runs the pipelines of its one pack.</summary>
    Engine = 1,

    /// <summary>A developer app's workspace (PR 6); runs the pipelines of one published pack.</summary>
    App = 2,
}

/// <summary>
/// FR-443: what the kind rule needs to know about a project: its kind and the id of the pack it is bound to (the engine
/// pack id an official pack registers, e.g. <c>coach</c>; <c>null</c> for an SDLC project, which runs the host's own pack).
/// </summary>
public sealed record ProjectPackBinding(ProjectKind Kind, string? PackId);

/// <summary>
/// FR-443, §4.101 (1.0.0): which pipelines may run on which projects. The SDLC pipeline (the pipelines of the host's pack,
/// <c>sdlcPackId</c>) runs only on <see cref="ProjectKind.Sdlc"/> projects; any other pipeline only on an
/// <see cref="ProjectKind.Engine"/> or <see cref="ProjectKind.App"/> project whose pack owns it. Schedules and webhooks
/// follow the same rule. Anything else is <c>PROJECT_KIND_MISMATCH</c>.
/// </summary>
public static class ProjectKindRules
{
    /// <summary>The user-facing copy of <c>PROJECT_KIND_MISMATCH</c> (SPEC §6 error table).</summary>
    public const string MismatchMessage = "This pipeline can't run in this project.";

    /// <summary>Whether a pipeline of pack <paramref name="pipelinePackId"/> may run on <paramref name="project"/>.</summary>
    /// <param name="project">The project's kind and pack.</param>
    /// <param name="pipelinePackId">The id of the pack that registered the pipeline.</param>
    /// <param name="sdlcPackId">The host's SDLC pack id (<c>sdlc</c>).</param>
    public static bool MayRun(ProjectPackBinding project, string pipelinePackId, string sdlcPackId)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrEmpty(pipelinePackId);
        ArgumentException.ThrowIfNullOrEmpty(sdlcPackId);
        var isSdlcPipeline = string.Equals(pipelinePackId, sdlcPackId, StringComparison.Ordinal);
        return project.Kind switch
        {
            ProjectKind.Sdlc => isSdlcPipeline,
            ProjectKind.Engine or ProjectKind.App =>
                !isSdlcPipeline && project.PackId is { } packId && string.Equals(packId, pipelinePackId, StringComparison.Ordinal),
            _ => false,
        };
    }

    /// <summary><c>null</c> when the pipeline may run on the project, else the <c>PROJECT_KIND_MISMATCH</c> error.</summary>
    public static DomainError? Check(ProjectPackBinding project, string pipelinePackId, string sdlcPackId) =>
        MayRun(project, pipelinePackId, sdlcPackId) ? null : Mismatch();

    public static DomainError Mismatch() => new(EngineErrorCodes.ProjectKindMismatch, MismatchMessage);
}

using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-449, FR-466 (1.0.0): a pipeline definition by hash as the definition and graph endpoints show it. An official
/// definition (registered or stored) is shown to any signed-in user, as before. A user pack's definition is shown only
/// through a project the caller can view: a run there pinned to it (with <c>projectId</c>, a run of that
/// project; without, of any visible project), or (with <c>projectId</c>) that project's draft as it compiles
/// now. Anything else is <c>null</c> (404), so another project's user pipeline never leaks.
/// </summary>
internal static class UserPackDefinitions
{
    public static async Task<ResolvedDefinition?> ResolveVisibleAsync(
        string pipelineId,
        string hash,
        Guid? projectId,
        PipelineDefinitionResolver definitions,
        IRunAccessPolicy access,
        IEngineDbContext db,
        UserPackRuns userPacks,
        CancellationToken cancellationToken)
    {
        if (hash.Length > 128)
        {
            return null;
        }

        var resolved = await definitions.ResolveAsync(hash, cancellationToken);
        if (resolved is not null && !UserPackIds.IsUserPack(resolved.PackId))
        {
            return string.Equals(resolved.Definition.Pipeline, pipelineId, StringComparison.Ordinal) ? resolved : null;
        }

        var runs = db.PipelineRuns.AsNoTracking().Where(r => r.PipelineId == pipelineId && r.DefinitionHash == hash && r.PackVersionId != null);
        if (projectId is { } id)
        {
            if (await access.CheckViewAsync(id, cancellationToken) is not null)
            {
                return null;
            }

            runs = runs.Where(r => r.ProjectId == id);
        }
        else
        {
            var visible = await access.VisibleProjectIdsAsync(cancellationToken);
            runs = runs.Where(r => visible.Contains(r.ProjectId));
        }

        var run = await runs.OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(cancellationToken);
        if (run is not null && await definitions.ResolveAsync(run, cancellationToken) is { } pinned)
        {
            return pinned;
        }

        if (projectId is { } project && await userPacks.DraftPipelinesAsync(project, cancellationToken) is { } drafts
            && drafts.Pipelines.FirstOrDefault(p => p.Hash == hash && p.Definition!.Pipeline == pipelineId) is { } draft)
        {
            return new ResolvedDefinition(hash, draft.PackId, draft.Definition!, true);
        }

        return null;
    }
}

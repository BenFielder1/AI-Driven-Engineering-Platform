using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-452, FR-463, FR-464 (1.0.0): the engine's view of the host's user packs (<c>packs</c>, <c>pack_*</c>,
/// <c>pack_versions</c>). A project runs a user pack only when it is an engine project bound to its own user pack.
/// </summary>
internal sealed class UserPackStore(TevrinDbContext db) : IUserPackStore
{
    public async Task<UserPackDraft?> FindDraftAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await db.Packs.AsNoTracking()
            .Where(k => k.Kind == PackKind.User && k.ProjectId == projectId
                && db.Projects.Any(p => p.Id == projectId && p.Kind == ProjectKind.Engine && p.PackId == k.Id))
            .Select(k => new { k.Id, k.Slug })
            .FirstOrDefaultAsync(cancellationToken);
        return pack is null ? null : new UserPackDraft(pack.Id, pack.Slug, await UserPackContents.LoadAsync(db, pack.Id, cancellationToken));
    }

    public async Task<Guid> StoreDraftVersionAsync(Guid packId, string contentHash, string snapshot, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // FR-463: drafts are unique per (pack, content hash); a concurrent start storing the same snapshot loses quietly and
        // both read the one row.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO pack_versions (id, pack_id, state, version, content_hash, snapshot, created_at)
            VALUES ({Guid.CreateVersion7()}, {packId}, 'draft', NULL, {contentHash}, CAST({snapshot} AS jsonb), {now})
            ON CONFLICT (pack_id, content_hash) WHERE state = 'draft' DO NOTHING
            """,
            cancellationToken);
        return await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == packId && v.ContentHash == contentHash && v.State == PackVersionState.Draft)
            .Select(v => v.Id)
            .FirstAsync(cancellationToken);
    }

    public async Task<StoredUserPackVersion?> FindVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
        await db.PackVersions.AsNoTracking()
            .Where(v => v.Id == versionId)
            .Select(v => new StoredUserPackVersion(v.Id, v.ContentHash, v.Snapshot))
            .FirstOrDefaultAsync(cancellationToken);
}

/// <summary>FR-452: a user pack's rows as the engine's <see cref="UserPackContent"/>.</summary>
internal static class UserPackContents
{
    public static async Task<UserPackContent> LoadAsync(TevrinDbContext db, Guid packId, CancellationToken cancellationToken)
    {
        var agents = await db.PackAgents.AsNoTracking().Where(a => a.PackId == packId).ToListAsync(cancellationToken);
        var artifacts = await db.PackArtifactTemplates.AsNoTracking().Where(a => a.PackId == packId).ToListAsync(cancellationToken);
        var tools = await db.PackTools.AsNoTracking().Where(t => t.PackId == packId).ToListAsync(cancellationToken);
        var rules = await db.PackRules.AsNoTracking().Where(r => r.PackId == packId).ToListAsync(cancellationToken);
        var flows = await db.PackFlows.AsNoTracking().Where(f => f.PackId == packId).ToListAsync(cancellationToken);
        var pipelines = await db.PackPipelines.AsNoTracking().Where(p => p.PackId == packId).ToListAsync(cancellationToken);
        var secrets = await db.PackSecrets.AsNoTracking().Where(s => s.PackId == packId).Select(s => s.Name).ToListAsync(cancellationToken);
        return new UserPackContent
        {
            Agents = [.. agents.Select(a => new UserPackAgent(a.Key, a.Title, a.Description, a.Prompt, a.PromptVersion, a.Model, a.Tools))],
            Artifacts = [.. artifacts.Select(a => new UserPackArtifactTemplate(a.Key, a.Title, a.Format, a.Schema, a.Skeleton, a.Approval, a.Cascade, a.Input, a.Scope))],
            Tools = [.. tools.Select(t => new UserPackTool(t.Key, t.Title, t.Description, t.InputSchema, t.Method, t.Url, t.Headers, t.Tier))],
            Rules = [.. rules.Select(r => new UserPackRule(r.Key, r.Type, r.Title, r.Definition, r.Examples))],
            Flows = [.. flows.Select(f => new UserPackFlow(f.Key, f.Title, f.Kind, f.Config))],
            Pipelines = [.. pipelines.Select(p => new UserPackPipeline(p.Key, p.Title, p.Mode, p.Canvas, p.Yaml))],
            SecretNames = secrets,
        };
    }
}

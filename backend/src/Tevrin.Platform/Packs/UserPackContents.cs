using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-452 (1.0.0): a user pack's rows as the engine's <see cref="UserPackContent"/> (the editor, the draft runs and, from
/// M101, publishing read it). FR-522: the secrets come with their description and who provides them, never their values.
/// </summary>
public static class UserPackContents
{
    public static async Task<UserPackContent> LoadAsync(TevrinDbContext db, Guid packId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var agents = await db.PackAgents.AsNoTracking().Where(a => a.PackId == packId).ToListAsync(cancellationToken);
        var artifacts = await db.PackArtifactTemplates.AsNoTracking().Where(a => a.PackId == packId).ToListAsync(cancellationToken);
        var tools = await db.PackTools.AsNoTracking().Where(t => t.PackId == packId).ToListAsync(cancellationToken);
        var rules = await db.PackRules.AsNoTracking().Where(r => r.PackId == packId).ToListAsync(cancellationToken);
        var flows = await db.PackFlows.AsNoTracking().Where(f => f.PackId == packId).ToListAsync(cancellationToken);
        var pipelines = await db.PackPipelines.AsNoTracking().Where(p => p.PackId == packId).ToListAsync(cancellationToken);
        var secrets = await db.PackSecrets.AsNoTracking()
            .Where(s => s.PackId == packId)
            .Select(s => new { s.Name, s.Description, s.ProvidedBy })
            .ToListAsync(cancellationToken);
        return new UserPackContent
        {
            Agents = [.. agents.Select(a => new UserPackAgent(a.Key, a.Title, a.Description, a.Prompt, a.PromptVersion, a.Model, a.Tools) { Provider = a.Model is null ? null : a.Provider })],
            Artifacts = [.. artifacts.Select(a => new UserPackArtifactTemplate(a.Key, a.Title, a.Format, a.Schema, a.Skeleton, a.Approval, a.Cascade, a.Input, a.Scope))],
            Tools = [.. tools.Select(t => new UserPackTool(t.Key, t.Title, t.Description, t.InputSchema, t.Method, t.Url, t.Headers, t.Tier))],
            Rules = [.. rules.Select(r => new UserPackRule(r.Key, r.Type, r.Title, r.Definition, r.Examples))],
            Flows = [.. flows.Select(f => new UserPackFlow(f.Key, f.Title, f.Kind, f.Config))],
            Pipelines = [.. pipelines.Select(p => new UserPackPipeline(p.Key, p.Title, p.Mode, p.Canvas, p.Yaml))],
            SecretNames = [.. secrets.Select(s => s.Name)],
            Secrets = [.. secrets.Select(s => new UserPackSecret(s.Name, s.Description, ToEngine(s.ProvidedBy)))],
        };
    }

    /// <summary>FR-522: the stored provider as the engine's (same members).</summary>
    public static UserPackSecretProvider ToEngine(PackSecretProvider provider) => provider switch
    {
        PackSecretProvider.Either => UserPackSecretProvider.Either,
        PackSecretProvider.Consumer => UserPackSecretProvider.Consumer,
        _ => UserPackSecretProvider.Publisher,
    };
}

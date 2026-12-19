using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Llm;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-79, FR-606–FR-608: a project's LLM settings as <c>GET/PATCH …/settings/llm</c> return them: the default provider,
/// model and binding, the agents' own choices (Build projects only), and every provider in use with its connection.
/// </summary>
internal static class ProjectLlmView
{
    public static async Task<LlmSettingsDto> ToDtoAsync(
        TevrinDbContext db, ProjectLlmSettings s, ILlmProviderCatalog catalog, bool canBind, CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == s.ProjectId).Select(p => new { p.Kind, p.PackId }).FirstOrDefaultAsync(cancellationToken);
        var build = project is null || project.Kind == ProjectKind.Sdlc;
        var binding = await LlmBindings.LoadAsync(db, s, cancellationToken);
        var bound = binding is not null && binding.Provider == s.Provider ? binding : null;

        // FR-607: the connections bound for providers other than the default one.
        var others = await (
                from c in db.ProjectLlmConnections.AsNoTracking()
                join k in db.LlmCredentials.AsNoTracking() on c.CredentialId equals k.Id
                join u in db.Users.AsNoTracking() on k.UserId equals u.Id
                where c.ProjectId == s.ProjectId && c.Provider != s.Provider && k.Provider == c.Provider
                select new { c.Provider, k.Id, k.Label, k.Last4, k.Status, UserId = u.Id, u.Name })
            .ToListAsync(cancellationToken);
        var bindings = others.ToDictionary(
            o => o.Provider,
            o => new LlmBindingDto(o.Id, o.Provider, o.Label, o.Last4, o.Status, new LlmBindingUserDto(o.UserId, o.Name)));
        if (bound is not null)
        {
            bindings[s.Provider] = bound;
        }

        // FR-607 (Build: the settings' choices) and FR-608 (engine: the own pack's agents' choices).
        var choices = build ? s.ModelsByAgent : new Dictionary<string, LlmChoice>();
        var usedBy = build
            ? choices.GroupBy(c => c.Value.Provider).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(c => c.Key).Order(StringComparer.Ordinal)])
            : await PackAgentProvidersAsync(db, s.ProjectId, project?.PackId, cancellationToken);

        var inUse = new HashSet<LlmProvider>([s.Provider, .. bindings.Keys, .. usedBy.Keys]);
        var connections = LlmProviderKeys.DisplayOrder
            .Where(inUse.Contains)
            .OrderBy(p => p == s.Provider ? 0 : 1)
            .Select(p => new LlmProjectConnectionDto(
                p,
                p == s.Provider,
                catalog.IsEnabled(p) && ProjectSettingsRules.IsConfigured(p, catalog.HasSystemKey(p), bindings.ContainsKey(p)),
                bindings.GetValueOrDefault(p),
                usedBy.GetValueOrDefault(p) ?? []))
            .ToList();

        // FR-157: only the providers enabled on this deployment are listed.
        var providers = catalog.EnabledProviders
            .Select(p => new LlmProviderStatusDto(
                p,
                ProjectSettingsRules.IsConfigured(p, catalog.HasSystemKey(p), bindings.ContainsKey(p)),
                catalog.DefaultModel(p)))
            .ToList();
        return new LlmSettingsDto(
            s.Provider,
            s.DefaultModel,
            ProjectMapping.ToAgentModels(AgentModelRules.LegacyModels(choices, s.Provider)),
            bound is not null,
            providers,
            bound,
            canBind,
            choices.ToDictionary(c => c.Key, c => new AgentLlmChoiceDto { Provider = c.Value.Provider, Model = c.Value.Model }, StringComparer.Ordinal),
            build ? AgentModelRules.SettableAgents : [],
            connections);
    }

    /// <summary>FR-608: the providers an engine project's own pack's agents chose (a 1.0.0 model matched by the catalog).</summary>
    private static async Task<Dictionary<LlmProvider, IReadOnlyList<string>>> PackAgentProvidersAsync(
        TevrinDbContext db, Guid projectId, Guid? packId, CancellationToken cancellationToken)
    {
        if (packId is not { } id)
        {
            return [];
        }

        var agents = await (
                from a in db.PackAgents.AsNoTracking()
                join p in db.Packs.AsNoTracking() on a.PackId equals p.Id
                where a.PackId == id && p.Kind == PackKind.User && p.ProjectId == projectId && a.Model != null
                select new { a.Key, a.Provider, a.Model })
            .ToListAsync(cancellationToken);
        return agents
            .Select(a => (a.Key, Choice: LlmResolutionRules.Saved(a.Provider, a.Model, m => ModelCatalog.Find(m)?.Provider).Choice))
            .Where(a => a.Choice is not null)
            .GroupBy(a => a.Choice!.Provider)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(a => a.Key).Order(StringComparer.Ordinal)]);
    }
}

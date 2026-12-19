using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure.Llm;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Infrastructure.Agents;

/// <summary>FR-610 (1.1.0): the check before a Build action starts agents (§4.132 rule 1).</summary>
public interface IBuildLlmStartCheck
{
    /// <summary><c>PROVIDER_NOT_CONFIGURED</c> naming the agents (of <paramref name="agents"/>) whose own provider has no
    /// usable connection, or <c>MODEL_UNAVAILABLE</c> naming a retired model; <c>null</c> when they can start.</summary>
    Task<Tevrin.Engine.Domain.Common.DomainError?> CheckBuildAsync(Guid projectId, IReadOnlyList<string> agents, CancellationToken cancellationToken);
}

/// <summary>
/// §4.132, FR-606–FR-610 (1.1.0): the provider, model and key of an agent run. Build agents follow the project's own
/// choices (rule 1, <c>build_fix</c> uses <c>code_review</c>'s); an engine project's own pack runs its agents' choices (rule
/// 2); an installed pack (the official packs) and an app workspace honour an agent's choice only when the binding can
/// (rule 3); everything else runs on the project's (or app binding's) default (rule 4). The key is the connection the project
/// binds for that provider: the default provider's on <see cref="ProjectLlmSettings.CredentialId"/>, any other's in
/// <c>project_llm_connections</c>.
/// </summary>
internal sealed partial class LlmResolver(
    TevrinDbContext db,
    ILlmProviderCatalog catalog,
    ISecretProtector secrets,
    IEnumerable<ILlmProvider> providers,
    TimeProvider time,
    LlmModelListCache modelLists,
    ILogger<LlmResolver> logger) : ILlmResolver, ILlmStartCheck, IBuildLlmStartCheck
{
    public Task<ResolvedLlm> ResolveAsync(Guid projectId, string agent, CancellationToken cancellationToken) =>
        ResolveAsync(projectId, agent, null, cancellationToken);

    public async Task<ResolvedLlm> ResolveAsync(Guid projectId, string agent, LlmChoice? agentChoice, CancellationToken cancellationToken)
    {
        var project = await LoadAsync(projectId, cancellationToken);
        if (project.App && project.Settings is null)
        {
            // §4.115 (1.0.0): an app without a binding has no key, so the run fails PROVIDER_NOT_CONFIGURED without calling
            // a provider; never the project's settings, the server default or a system key.
            return new ResolvedLlm(LlmProvider.Anthropic, string.Empty, null, null)
            {
                OfferedModels = [.. catalog.Catalog(LlmProvider.Anthropic).Select(m => m.Id)],
                Disabled = !catalog.IsEnabled(LlmProvider.Anthropic),
            };
        }

        var resolution = Resolve(project, agent, agentChoice);
        var choice = resolution.Choice;
        var key = KeyFor(projectId, project, choice.Provider);
        var ownChoice = resolution.Rule != LlmResolutionRule.ProjectDefault;
        return new ResolvedLlm(choice.Provider, choice.Model, key.ApiKey, key.CredentialId)
        {
            // An agent choice that was considered decides the model (an installed pack's fallback runs the default's model);
            // otherwise an app run's binding offers its catalog's models to a 1.0.0 agent model (§4.115).
            OfferedModels = agentChoice is not null ? [choice.Model]
                : project.App ? [.. catalog.Catalog(choice.Provider).Select(m => m.Id)]
                : null,

            // FR-157: a provider turned off after an app or an agent chose it stops those runs (PROVIDER_NOT_CONFIGURED).
            Disabled = (project.App || ownChoice) && !catalog.IsEnabled(choice.Provider),
        };
    }

    public async Task<LlmKey> KeyAsync(Guid projectId, LlmProvider provider, CancellationToken cancellationToken)
    {
        var project = await LoadAsync(projectId, cancellationToken);
        return project.App && project.Settings is null ? LlmKey.None : KeyFor(projectId, project, provider);
    }

    public ILlmProvider ProviderFor(LlmProvider provider) =>
        providers.LastOrDefault(p => p.Kind == provider)
        ?? throw new InvalidOperationException($"No ILlmProvider is registered for {provider}.");

    /// <summary>FR-610: an engine or app run's start, checked for every agent of <paramref name="definition"/>.</summary>
    public async Task<Tevrin.Engine.Domain.Common.DomainError?> CheckAsync(Guid projectId, PipelineDefinition definition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var project = await LoadAsync(projectId, cancellationToken);
        if (project.App && project.Settings is null)
        {
            return null; // the app's own check refuses it (AppLlmBindingRules, PROVIDER_NOT_CONFIGURED)
        }

        var agents = AgentLlmChoices.AllOf(definition).Select(a => (a.Agent, Resolve(project, a.Agent, a.Choice))).ToList();
        return Check(agents);
    }

    /// <summary>FR-610: a Build start that runs <paramref name="agents"/> (rule 1).</summary>
    public async Task<Tevrin.Engine.Domain.Common.DomainError?> CheckBuildAsync(Guid projectId, IReadOnlyList<string> agents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(agents);
        var project = await LoadAsync(projectId, cancellationToken);
        return Check([.. agents.Select(a => (AgentModelRules.ModelKey(a), Resolve(project, a, null)))]);
    }

    private Tevrin.Engine.Domain.Common.DomainError? Check(IReadOnlyList<(string Agent, LlmResolution Resolution)> agents) =>
        LlmResolutionRules.CheckStart(
            agents,
            DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime),
            c => ModelCatalog.Find(c.Provider, c.Model)?.RetiresOn,
            AgentModelRules.Title);

    /// <summary>§4.132 for one agent of <paramref name="project"/>.</summary>
    private LlmResolution Resolve(ProjectLlm project, string agent, LlmChoice? agentChoice)
    {
        bool HasConnection(LlmProvider provider) => this.HasConnection(project, provider);
        if (project.Scope == LlmProjectScope.Build)
        {
            return AgentModelRules.Resolve(agent, project.Default.Provider, project.Default.Model, project.Settings?.ModelsByAgent, HasConnection);
        }

        return LlmResolutionRules.Resolve(project.Scope, agentChoice, project.Default, HasConnection, c => Offers(project, c));
    }

    /// <summary>
    /// Rule 3: the provider's catalog (the model catalog and the operator's additions) lists the model, or the bound key
    /// offers it: its models list (FR-603, kept an hour) when one was fetched; without one, an OpenRouter key is taken to
    /// offer any model (OpenRouter routes hundreds the catalog doesn't list). No provider is called here.
    /// </summary>
    private bool Offers(ProjectLlm project, LlmChoice choice)
    {
        if (catalog.Catalog(choice.Provider).Any(m => string.Equals(m.Id, choice.Model, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (project.Bound.GetValueOrDefault(choice.Provider) is not { } bound)
        {
            return false;
        }

        return modelLists.TryGet(bound.Id, out var listed, out _)
            ? listed.Any(m => string.Equals(m.Id, choice.Model, StringComparison.OrdinalIgnoreCase))
            : choice.Provider == LlmProvider.Openrouter;
    }

    /// <summary>
    /// A usable connection for <paramref name="provider"/>: the provider is enabled, and it needs no key, the project (or
    /// app binding) binds a connection for it, or (not for apps) an allowed system key exists.
    /// </summary>
    private bool HasConnection(ProjectLlm project, LlmProvider provider) =>
        catalog.IsEnabled(provider)
        && (!ProjectSettingsRules.RequiresApiKey(provider)
            || project.Bound.ContainsKey(provider)
            || (!project.App && catalog.HasSystemKey(provider)));

    /// <summary>The project's scope, default choice and bound connections (FR-79, FR-607), or the app's binding (§4.115).</summary>
    private async Task<ProjectLlm> LoadAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if (await AppBindingAsync(projectId, cancellationToken) is { } app)
        {
            return app;
        }

        var settings = await db.ProjectLlmSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == projectId, cancellationToken);
        var provider = settings?.Provider ?? catalog.FallbackProvider;
        var model = settings is not null && !string.IsNullOrWhiteSpace(settings.DefaultModel) ? settings.DefaultModel.Trim() : catalog.DefaultModel(provider);

        var bound = new Dictionary<LlmProvider, LlmCredential>();
        if (settings?.CredentialId is { } credentialId
            && await db.LlmCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.Id == credentialId, cancellationToken) is { } credential
            && credential.Provider == provider)
        {
            // A binding counts only for the provider the project is set to (bindings always match it, FR-79).
            bound[provider] = credential;
        }

        var others = await (
                from c in db.ProjectLlmConnections.AsNoTracking()
                join k in db.LlmCredentials.AsNoTracking() on c.CredentialId equals k.Id
                where c.ProjectId == projectId && c.Provider != provider && k.Provider == c.Provider
                select k)
            .ToListAsync(cancellationToken);
        foreach (var other in others)
        {
            bound[other.Provider] = other;
        }

        return new ProjectLlm(await ScopeAsync(projectId, cancellationToken), settings, new LlmChoice(provider, model), bound, App: false);
    }

    /// <summary>§4.132: a Build project (rule 1), an engine project on its own user pack (rule 2), or on an official or
    /// installed pack (rule 3).</summary>
    private async Task<LlmProjectScope> ScopeAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => new { p.Kind, p.PackId }).FirstOrDefaultAsync(cancellationToken);
        if (project is null || project.Kind == ProjectKind.Sdlc)
        {
            return LlmProjectScope.Build;
        }

        var ownPack = project.PackId is { } packId
            && await db.Packs.AsNoTracking().AnyAsync(p => p.Id == packId && p.Kind == PackKind.User && p.ProjectId == projectId, cancellationToken);
        return ownPack ? LlmProjectScope.OwnPack : LlmProjectScope.Installed;
    }

    /// <summary>
    /// §4.115: when <paramref name="projectId"/> is an app workspace, its app's binding (its provider and model, and the bound
    /// connection only when it is the app owner's); <c>null</c> for any other project.
    /// </summary>
    private async Task<ProjectLlm?> AppBindingAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var app = await db.AppWorkspaces.AsNoTracking()
            .Where(w => w.ProjectId == projectId)
            .Join(db.DeveloperApps.AsNoTracking(), w => w.AppId, a => a.Id, (w, a) => new { a.OwnerUserId, a.LlmProvider, a.LlmModel, a.LlmCredentialId })
            .FirstOrDefaultAsync(cancellationToken);
        if (app is null)
        {
            return null;
        }

        if (app.LlmProvider is not { } provider || string.IsNullOrWhiteSpace(app.LlmModel))
        {
            return new ProjectLlm(LlmProjectScope.Installed, null, new LlmChoice(LlmProvider.Anthropic, string.Empty), new Dictionary<LlmProvider, LlmCredential>(), App: true);
        }

        var settings = new ProjectLlmSettings { ProjectId = projectId, Provider = provider, DefaultModel = app.LlmModel, CredentialId = app.LlmCredentialId };
        var bound = new Dictionary<LlmProvider, LlmCredential>();
        if (app.LlmCredentialId is { } credentialId
            && await db.LlmCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.Id == credentialId && c.UserId == app.OwnerUserId, cancellationToken) is { } credential
            && credential.Provider == provider)
        {
            bound[provider] = credential;
        }

        return new ProjectLlm(LlmProjectScope.Installed, settings, new LlmChoice(provider, app.LlmModel.Trim()), bound, App: true);
    }

    private LlmKey KeyFor(Guid projectId, ProjectLlm project, LlmProvider provider)
    {
        var bound = project.Bound.GetValueOrDefault(provider);
        var allowSystemKeys = !project.App && catalog.AllowSystemKeys;
        switch (LlmConnectionRules.ChooseKey(provider, bound?.Provider, allowSystemKeys, allowSystemKeys && catalog.HasSystemKey(provider)))
        {
            case LlmKeySource.Connection:
                if (secrets.TryUnprotect(bound!.SecretEncrypted, out var key) && !string.IsNullOrWhiteSpace(key))
                {
                    return new LlmKey(key, bound.Id);
                }

                LogUnreadableKey(logger, projectId, bound.Id);
                return new LlmKey(null, bound.Id);

            case LlmKeySource.System:
                return new LlmKey(catalog.SystemApiKey(provider), null);

            default:
                return LlmKey.None;
        }
    }

    /// <summary>A project's LLM context: its §4.132 scope, saved settings (or the app's binding as settings), default choice,
    /// and the connections bound per provider.</summary>
    private sealed record ProjectLlm(
        LlmProjectScope Scope,
        ProjectLlmSettings? Settings,
        LlmChoice Default,
        IReadOnlyDictionary<LlmProvider, LlmCredential> Bound,
        bool App);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The bound LLM connection {CredentialId} of project {ProjectId} can't be decrypted; runs fail as not configured until it is saved again")]
    private static partial void LogUnreadableKey(ILogger logger, Guid projectId, Guid credentialId);
}

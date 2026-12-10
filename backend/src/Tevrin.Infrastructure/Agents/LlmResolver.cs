using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure.Llm;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Infrastructure.Agents;

internal sealed partial class LlmResolver(
    TevrinDbContext db,
    ILlmProviderCatalog catalog,
    ISecretProtector secrets,
    IEnumerable<ILlmProvider> providers,
    ILogger<LlmResolver> logger) : ILlmResolver
{
    public async Task<ResolvedLlm> ResolveAsync(Guid projectId, string agent, CancellationToken cancellationToken)
    {
        if (await AppBindingAsync(projectId, cancellationToken) is { } app)
        {
            // §4.115 (1.0.0): an app workspace's run uses the app's binding only: its provider and model, the owner's
            // connection named in it, never the project's settings, the server default or a system key. No binding: no key,
            // so the run fails PROVIDER_NOT_CONFIGURED without calling a provider.
            var provider = app.Settings?.Provider ?? LlmProvider.Anthropic;
            var appKey = KeyFor(projectId, app.Settings, app.Bound, provider, allowSystemKeys: false);
            return new ResolvedLlm(provider, app.Settings?.DefaultModel ?? string.Empty, app.Settings is null ? null : appKey.ApiKey, appKey.CredentialId)
            {
                OfferedModels = [.. catalog.Catalog(provider).Select(m => m.Id)],

                // FR-157: a provider turned off after the app bound it stops the app's runs (PROVIDER_NOT_CONFIGURED).
                Disabled = !catalog.IsEnabled(provider),
            };
        }

        var (settings, bound) = await LoadAsync(projectId, cancellationToken);
        LlmChoice choice;
        if (settings is not null && !string.IsNullOrWhiteSpace(settings.DefaultModel))
        {
            choice = AgentModelRules.ChooseModel(agent, settings.Provider, settings.DefaultModel, settings.ModelsByAgent);
        }
        else
        {
            var provider = settings?.Provider ?? catalog.FallbackProvider;
            choice = AgentModelRules.ChooseModel(agent, provider, catalog.DefaultModel(provider), catalog.DefaultAgentModels(provider));
        }

        var key = KeyFor(projectId, settings, bound, choice.Provider);
        return new ResolvedLlm(choice.Provider, choice.Model, key.ApiKey, key.CredentialId);
    }

    public async Task<LlmKey> KeyAsync(Guid projectId, LlmProvider provider, CancellationToken cancellationToken)
    {
        if (await AppBindingAsync(projectId, cancellationToken) is { } app)
        {
            return app.Settings is null ? LlmKey.None : KeyFor(projectId, app.Settings, app.Bound, provider, allowSystemKeys: false);
        }

        var (settings, bound) = await LoadAsync(projectId, cancellationToken);
        return KeyFor(projectId, settings, bound, provider);
    }

    public ILlmProvider ProviderFor(LlmProvider provider) =>
        providers.LastOrDefault(p => p.Kind == provider)
        ?? throw new InvalidOperationException($"No ILlmProvider is registered for {provider}.");

    /// <summary>The project's settings and, if bound, its connection (FR-79).</summary>
    private async Task<(ProjectLlmSettings? Settings, LlmCredential? Bound)> LoadAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var settings = await db.ProjectLlmSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == projectId, cancellationToken);
        var bound = settings?.CredentialId is { } credentialId
            ? await db.LlmCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.Id == credentialId, cancellationToken)
            : null;
        return (settings, bound);
    }

    /// <summary>
    /// §4.115: when <paramref name="projectId"/> is an app workspace, its app's binding as project settings (no per-agent
    /// models) and the bound connection, only when it is the app owner's; <c>null</c> for any other project.
    /// </summary>
    private async Task<(ProjectLlmSettings? Settings, LlmCredential? Bound)?> AppBindingAsync(Guid projectId, CancellationToken cancellationToken)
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
            return (null, null);
        }

        var settings = new ProjectLlmSettings { ProjectId = projectId, Provider = provider, DefaultModel = app.LlmModel, CredentialId = app.LlmCredentialId };
        var bound = app.LlmCredentialId is { } credentialId
            ? await db.LlmCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.Id == credentialId && c.UserId == app.OwnerUserId, cancellationToken)
            : null;
        return (settings, bound);
    }

    private LlmKey KeyFor(Guid projectId, ProjectLlmSettings? settings, LlmCredential? bound, LlmProvider provider, bool allowSystemKeys = true)
    {
        // A binding counts only for the provider the project is set to (bindings always match it, FR-79).
        var boundProvider = settings is not null && bound is not null && settings.Provider == bound.Provider ? bound.Provider : (LlmProvider?)null;
        switch (LlmConnectionRules.ChooseKey(provider, boundProvider, allowSystemKeys && catalog.AllowSystemKeys, allowSystemKeys && catalog.HasSystemKey(provider)))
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The bound LLM connection {CredentialId} of project {ProjectId} can't be decrypted; runs fail as not configured until it is saved again")]
    private static partial void LogUnreadableKey(ILogger logger, Guid projectId, Guid credentialId);
}

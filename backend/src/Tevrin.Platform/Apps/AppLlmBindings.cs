using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.Platform.Apps;

/// <summary>FR-497: an app's LLM binding as its owner sees it: whether it can run the app's runs, and the bound
/// connection's label and last 4 characters (never its key).</summary>
public sealed record AppLlmBindingView(
    LlmProvider? Provider, string? Model, Guid? CredentialId, string? CredentialLabel, string? CredentialLast4, bool Usable, string? Problem);

/// <summary>
/// FR-497, §4.115 (1.0.0, M103): reading and setting an app's LLM binding (owner only; the endpoint checks ownership). The
/// rules are <see cref="AppLlmBindingRules"/>; the binding names one of the owner's own connections, which this reads
/// without decrypting.
/// </summary>
public sealed class AppLlmBindings(TevrinDbContext db, AppLlmProviders providers, TimeProvider time)
{
    public async Task<AppLlmBindingView> GetAsync(DeveloperApp app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var connection = await ConnectionAsync(app.LlmCredentialId, cancellationToken);
        var problem = AppLlmBindingRules.CheckUsable(
            new AppLlmBinding(app.LlmProvider, app.LlmModel, app.LlmCredentialId),
            connection is null ? null : new AppLlmConnection(connection.Id, connection.UserId, connection.Provider),
            app.OwnerUserId,
            providers.IsEnabled);
        var mine = connection is not null && connection.UserId == app.OwnerUserId;
        return new AppLlmBindingView(
            app.LlmProvider, app.LlmModel, app.LlmCredentialId, mine ? connection!.Label : null, mine ? connection!.Last4 : null, problem is null, problem?.Message);
    }

    /// <summary>FR-497: sets the binding (the rules' errors: <c>VALIDATION</c>, <c>NOT_FOUND</c>, <c>CREDENTIAL_NOT_OWNER</c>;
    /// FR-157: 400 <c>LLM_PROVIDER_UNAVAILABLE</c> on field <c>provider</c> for a provider this deployment turned off). All
    /// three fields <c>null</c> clears the binding (app runs then stop with <c>PROVIDER_NOT_CONFIGURED</c>),
    /// with a <c>SETTINGS_UPDATED</c> host event (never a key).</summary>
    public async Task<Result<AppLlmBindingView>> SetAsync(
        DeveloperApp app, LlmProvider? provider, string? model, Guid? credentialId, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);

        // FR-157: a provider this deployment turned off can't be bound, as on a project's settings (LLM_PROVIDER_UNAVAILABLE).
        if (provider is { } chosen && LlmProviderRules.IsEnabled(chosen, providers.IsEnabled(chosen)) is { IsFailure: true } off)
        {
            return Result.Failure<AppLlmBindingView>(off.Error! with { Field = "provider" });
        }

        var connection = await ConnectionAsync(credentialId, cancellationToken);
        var checkedBinding = AppLlmBindingRules.CheckSet(
            provider, model, credentialId, connection is null ? null : new AppLlmConnection(connection.Id, connection.UserId, connection.Provider), app.OwnerUserId);
        if (checkedBinding.IsFailure)
        {
            return Result.Failure<AppLlmBindingView>(checkedBinding.Error!);
        }

        var binding = checkedBinding.Value;
        app.LlmProvider = binding.Provider;
        app.LlmModel = binding.Model;
        app.LlmCredentialId = binding.CredentialId;
        app.Version++;
        db.AddHostEvent(
            EventTypes.SettingsUpdated,
            new { appId = app.Id, clientId = app.ClientId, llm = new { provider = binding.Provider, model = binding.Model, credentialId = binding.CredentialId } },
            actor,
            time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await GetAsync(app, cancellationToken));
    }

    private async Task<LlmCredential?> ConnectionAsync(Guid? id, CancellationToken cancellationToken) =>
        id is { } credentialId ? await db.LlmCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.Id == credentialId, cancellationToken) : null;
}

using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Platform.Domain.Apps;

/// <summary>FR-497: an app's LLM binding as stored: provider, model and the owner's connection (any may be unset).</summary>
public sealed record AppLlmBinding(LlmProvider? Provider, string? Model, Guid? CredentialId);

/// <summary>FR-497: a connection as the binding rules see it: whose it is and its provider (never its key).</summary>
public sealed record AppLlmConnection(Guid Id, Guid UserId, LlmProvider Provider);

/// <summary>
/// FR-497, §4.115 (1.0.0, M103): an app's LLM binding, pure. Runs in the app's workspaces use the binding's provider and
/// model, and, for a provider that needs a key (Anthropic, OpenAI), only the app owner's connection named in it: never the
/// publisher's connections and never a system key. A start without a usable binding is refused with 409
/// <c>PROVIDER_NOT_CONFIGURED</c> before any workspace or run exists.
/// </summary>
public static class AppLlmBindingRules
{
    public const int ModelMaxLength = 200;

    /// <summary>FR-497: no binding (all three unset).</summary>
    public static readonly AppLlmBinding Cleared = new(null, null, null);

    /// <summary>FR-497: <c>null</c> when <paramref name="binding"/> can run the app's runs; else the refusal. A provider and
    /// a model are needed, the provider turned on by this deployment (<paramref name="providerEnabled"/>, FR-157: turning
    /// it off later stops the app's runs), and for a keyed provider the owner's own connection for that provider.</summary>
    public static DomainError? CheckUsable(AppLlmBinding binding, AppLlmConnection? connection, Guid ownerId, Func<LlmProvider, bool> providerEnabled)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(providerEnabled);
        if (binding.Provider is not { } provider || string.IsNullOrWhiteSpace(binding.Model))
        {
            return NotConfigured("This app has no LLM binding. Its owner sets one on the app's Settings page.");
        }

        if (!providerEnabled(provider))
        {
            return NotConfigured($"The {provider.ToWire()} AI provider this app is bound to is turned off on this server. Its owner chooses another one on the app's Settings page.");
        }

        if (!LlmProviderKeys.Required(provider))
        {
            return null;
        }

        return connection is not null && connection.Id == binding.CredentialId && connection.UserId == ownerId && connection.Provider == provider
            ? null
            : NotConfigured("This app's LLM binding has no usable connection. Its owner binds one of their connections on the app's Settings page.");
    }

    /// <summary>
    /// FR-497: the owner's PUT. A provider and a model (at most 200 characters) are required; a keyed provider needs a
    /// connection (<c>credentialId</c>) that exists (404 <c>NOT_FOUND</c>), is the owner's (403
    /// <c>CREDENTIAL_NOT_OWNER</c>) and is for that provider (400 <c>VALIDATION</c>); a keyless one takes none. Returns
    /// the binding to store (model trimmed, no connection for a keyless provider). All three <c>null</c> clears it
    /// (<see cref="Cleared"/>).
    /// </summary>
    public static Result<AppLlmBinding> CheckSet(LlmProvider? provider, string? model, Guid? credentialId, AppLlmConnection? connection, Guid ownerId)
    {
        // Nothing sent clears the binding: the app's runs stop (PROVIDER_NOT_CONFIGURED) until its owner sets one again.
        if (provider is null && model is null && credentialId is null)
        {
            return Result.Success(Cleared);
        }

        if (provider is not { } chosen)
        {
            return Invalid("provider", "provider is required.");
        }

        if (string.IsNullOrWhiteSpace(model) || model.Trim().Length > ModelMaxLength || model.Any(char.IsControl))
        {
            return Invalid("model", $"model is required (at most {ModelMaxLength} characters).");
        }

        if (!LlmProviderKeys.Required(chosen))
        {
            return credentialId is null
                ? Result.Success(new AppLlmBinding(chosen, model.Trim(), null))
                : Invalid("credentialId", "This provider needs no connection.");
        }

        if (credentialId is null)
        {
            return Invalid("credentialId", "Choose one of your connections for this provider.");
        }

        if (connection is null)
        {
            return Result.Failure<AppLlmBinding>(new DomainError(EngineErrorCodes.NotFound, "The connection was not found.") { Field = "credentialId" });
        }

        if (connection.UserId != ownerId)
        {
            return Result.Failure<AppLlmBinding>(new DomainError(EngineErrorCodes.CredentialNotOwner, "You can only bind your own connections.") { Field = "credentialId" });
        }

        return connection.Provider == chosen
            ? Result.Success(new AppLlmBinding(chosen, model.Trim(), connection.Id))
            : Invalid("credentialId", "That connection is for another provider.");
    }

    private static DomainError NotConfigured(string message) => new(EngineErrorCodes.ProviderNotConfigured, message);

    private static Result<AppLlmBinding> Invalid(string field, string message) =>
        Result.Failure<AppLlmBinding>(new DomainError(EngineErrorCodes.Validation, message) { Field = field });
}

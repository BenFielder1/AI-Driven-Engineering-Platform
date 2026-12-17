using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Connections;

/// <summary>
/// FR-602: a model's price in USD per million tokens: <c>cachedInput</c> for cache reads, <c>cacheWrite</c> for cache writes
/// (<c>null</c>: written tokens cost the input price; <c>cacheWriteUnknown</c>: the provider states no write price),
/// <c>longPrompt</c> for requests from <c>fromInputTokens</c> input tokens, and <c>changesOn</c>, the day a known new price
/// starts.
/// </summary>
public sealed record LlmModelPriceDto(
    decimal Input,
    decimal CachedInput,
    decimal Output,
    decimal? CacheWrite,
    bool CacheWriteUnknown,
    LlmModelPriceTierDto? LongPrompt,
    DateOnly? ChangesOn);

/// <summary>FR-602: a long-prompt tier (§4.133): from <c>fromInputTokens</c> input tokens the whole request costs these rates.</summary>
public sealed record LlmModelPriceTierDto(long FromInputTokens, decimal Input, decimal? CachedInput, decimal Output, decimal? CacheWrite);

/// <summary>
/// FR-603: a model a connection's key can use. <c>inCatalog</c>: it is in Tevrin's model catalog (§4.133), which gives the
/// name, <c>recommended</c>, <c>inPicker</c> (false for older models kept for projects that use them) and
/// <c>retiresOn</c>. <c>retiringSoon</c>: retiring within 30 days; <c>retired</c>: the date has passed. Limits come from the
/// provider's models endpoint where it gives them, else the catalog (<c>null</c>: not stated). <c>price</c> <c>null</c>:
/// cost unknown (never 0).
/// </summary>
public sealed record LlmConnectionModelDto(
    string Id,
    string Name,
    bool InCatalog,
    bool Recommended,
    bool InPicker,
    int? ContextTokens,
    int? MaxOutputTokens,
    LlmModelPriceDto? Price,
    DateOnly? RetiresOn,
    bool RetiringSoon,
    bool Retired);

/// <summary>FR-603: the models a connection's key can use, catalog models first then the others by id; <c>fetchedAt</c> is
/// when the provider was asked (the list is kept an hour) and <c>catalogCheckedOn</c> when the catalog was checked.</summary>
public sealed record LlmConnectionModelsDto(
    Guid ConnectionId,
    LlmProvider Provider,
    IReadOnlyList<LlmConnectionModelDto> Models,
    DateTimeOffset FetchedAt,
    DateOnly CatalogCheckedOn);

/// <summary>FR-603: each connection's provider models list, kept one hour (process-wide).</summary>
public sealed class LlmModelListCache(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<Guid, (IReadOnlyList<ProviderListedModel> Models, DateTimeOffset FetchedAt)> _entries = new();

    public bool TryGet(Guid connectionId, out IReadOnlyList<ProviderListedModel> models, out DateTimeOffset fetchedAt)
    {
        if (_entries.TryGetValue(connectionId, out var entry) && entry.FetchedAt + Lifetime > time.GetUtcNow())
        {
            (models, fetchedAt) = entry;
            return true;
        }

        _entries.TryRemove(connectionId, out _);
        (models, fetchedAt) = ([], default);
        return false;
    }

    public DateTimeOffset Set(Guid connectionId, IReadOnlyList<ProviderListedModel> models)
    {
        var now = time.GetUtcNow();
        _entries[connectionId] = (models, now);
        return now;
    }
}

/// <summary>FR-603: <c>GET /api/me/connections/llm/{id}/models</c>.</summary>
public static partial class LlmConnectionModelEndpoints
{
    public static IServiceCollection AddLlmConnectionModels(this IServiceCollection services) =>
        services.AddSingleton<LlmModelListCache>();

    internal static void Map(RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/models", ListLlmConnectionModels)
            .WithName("ListLlmConnectionModels")
            .WithSummary("FR-603: the models one of the caller's LLM connections can use, from the provider's models list (kept an hour): catalog models first, then the others by id, each with its catalog details, price (null: cost unknown) and retirement flags. 409 CREDENTIAL_INVALID if the provider rejects the key; 503 LLM_PROVIDER_UNAVAILABLE if it can't be reached or is turned off.")
            .Produces<LlmConnectionModelsDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    private static async Task<Results<Ok<LlmConnectionModelsDto>, ProblemHttpResult>> ListLlmConnectionModels(
        Guid id,
        ICurrentUser currentUser,
        TevrinDbContext db,
        ISecretProtector secrets,
        ILlmModelLister lister,
        Infrastructure.Llm.ILlmProviderCatalog catalog,
        LlmModelListCache cache,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var credential = await db.LlmCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);
        if (credential is null)
        {
            return ApiProblems.NotFound("The connection was not found.");
        }

        // FR-157: a turned-off provider is never called.
        if (LlmProviderRules.IsEnabled(credential.Provider, catalog.IsEnabled(credential.Provider)) is { IsFailure: true } disabled)
        {
            return ApiProblems.FromError(disabled.Error!, StatusCodes.Status503ServiceUnavailable);
        }

        if (!cache.TryGet(credential.Id, out var listed, out var fetchedAt))
        {
            if (!secrets.TryUnprotect(credential.SecretEncrypted, out var key) || key.Length == 0)
            {
                return ApiProblems.FromError(new DomainError(ErrorCodes.CredentialInvalid, "The saved key can't be decrypted. Add the key again."), StatusCodes.Status409Conflict);
            }

            try
            {
                listed = await lister.ListAsync(credential.Provider, key, cancellationToken);
            }
            catch (LlmProviderException ex)
            {
                var logger = loggers.CreateLogger(typeof(LlmConnectionModelEndpoints));
                LogListFailed(logger, credential.Id, credential.Provider, ex.StatusCode);
                return ex.StatusCode is 401 or 403
                    ? ApiProblems.FromError(new DomainError(ErrorCodes.CredentialInvalid, $"{credential.Provider.ToWire()} rejected the key. Check it or add a new one."), StatusCodes.Status409Conflict)
                    : ApiProblems.FromError(new DomainError(ErrorCodes.LlmProviderUnavailable, $"The models couldn't be listed: {ex.Message}"), StatusCodes.Status503ServiceUnavailable);
            }

            fetchedAt = cache.Set(credential.Id, listed);
        }

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var models = ModelCatalogRules.ForConnection(ModelCatalog.For(credential.Provider), listed, today)
            .Select(m => ToDto(m, today))
            .ToList();
        return TypedResults.Ok(new LlmConnectionModelsDto(credential.Id, credential.Provider, models, fetchedAt, ModelCatalog.CheckedOn));
    }

    private static LlmConnectionModelDto ToDto(ConnectionModel model, DateOnly today)
    {
        var entry = model.Catalog;
        var rate = entry is null ? model.Listed.Price : entry.PriceOn(today);
        var changesOn = entry?.Prices.Where(p => p.From > today).Min(p => p.From);
        return new LlmConnectionModelDto(
            model.Id,
            entry?.Name ?? model.Listed.Name ?? model.Id,
            entry is not null,
            entry?.Recommended ?? false,
            entry?.InPicker ?? true,
            model.ContextTokens,
            model.MaxOutputTokens,
            rate is null ? null : new LlmModelPriceDto(
                rate.Input,
                rate.CachedInput,
                rate.Output,
                rate.CacheWrite,
                rate.CacheWriteUnknown,
                rate.LongPrompt is { } tier ? new LlmModelPriceTierDto(tier.FromInputTokens, tier.Input, tier.CachedInput, tier.Output, tier.CacheWrite) : null,
                changesOn),
            entry?.RetiresOn,
            model.Retirement == ModelRetirement.Soon,
            model.Retirement == ModelRetirement.Retired);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Listing models for LLM connection {CredentialId} ({Provider}) failed (status {StatusCode})")]
    private static partial void LogListFailed(ILogger logger, Guid credentialId, LlmProvider provider, int? statusCode);
}

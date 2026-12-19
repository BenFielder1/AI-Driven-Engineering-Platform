using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Infrastructure.Llm;

/// <summary>FR-603: each connection's provider models list, kept one hour (process-wide). FR-609 (1.1.0): §4.132 rule 3
/// reads it to tell whether a bound key offers a model the catalog doesn't list.</summary>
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

/// <summary>Registration of <see cref="LlmModelListCache"/> (one per process).</summary>
public static class LlmModelListCacheRegistration
{
    public static IServiceCollection AddLlmModelListCache(this IServiceCollection services)
    {
        services.TryAddSingleton<LlmModelListCache>();
        return services;
    }
}

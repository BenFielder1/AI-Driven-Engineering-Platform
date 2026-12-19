using System.Collections.Concurrent;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-605: a provider wrapper that records the usage of every request it answers, so each request is priced on its own
/// (§4.134: a long-prompt tier applies per request). It passes every call through unchanged; a provider that doesn't call
/// tools is reported as not taking them, as the tool loop would find it.
/// </summary>
public sealed class LlmUsageMeter(ILlmProvider inner) : ILlmProvider, IToolCallingLlmProvider
{
    private readonly ConcurrentQueue<LlmUsage> _requests = new();

    public LlmProvider Kind => inner.Kind;

    /// <summary>The usage of each answered request, in order.</summary>
    public IReadOnlyList<LlmUsage> Requests => [.. _requests];

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        var completion = await inner.CompleteAsync(request, cancellationToken);
        _requests.Enqueue(new LlmUsage(completion.InputTokens, completion.CachedInputTokens, completion.CacheWriteTokens, completion.OutputTokens) { ProviderCost = completion.ProviderCost });
        return completion;
    }

    public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) =>
        inner is IToolCallingLlmProvider calling ? calling.SupportsToolsAsync(request, cancellationToken) : Task.FromResult(false);

    public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
    {
        var calling = inner as IToolCallingLlmProvider
            ?? throw new InvalidOperationException($"The {inner.Kind} provider doesn't call tools.");
        var turn = await calling.CompleteTurnAsync(toolRequest, cancellationToken);
        _requests.Enqueue(new LlmUsage(turn.InputTokens, turn.CachedInputTokens, turn.CacheWriteTokens, turn.OutputTokens) { ProviderCost = turn.ProviderCost });
        return turn;
    }
}

using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>A fake price source (no test calls Alpaca): it answers from <see cref="Bars"/> and <see cref="Asset"/> and
/// records every request.</summary>
internal sealed class FakePrices : IPriceHistorySource
{
    public Func<DateTimeOffset, DateTimeOffset, IReadOnlyList<DailyBar>> Bars { get; init; } = S.Between;

    public Func<string, MarketAsset> Asset { get; init; } = symbol => S.Asset(symbol);

    public List<string> Requests { get; } = [];

    public Task<IReadOnlyList<DailyBar>> GetDailyBarsAsync(string symbol, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        Requests.Add($"bars {symbol} {since:yyyy-MM-dd} {until:yyyy-MM-dd}");
        return Task.FromResult(Bars(since, until));
    }

    public Task<MarketAsset> GetAssetAsync(string symbol, CancellationToken cancellationToken)
    {
        Requests.Add("asset " + symbol);
        return Task.FromResult(Asset(symbol));
    }
}

/// <summary>A price source that always fails with <paramref name="error"/>.</summary>
internal sealed class FailingPrices(PriceHistoryException error) : IPriceHistorySource
{
    public Task<IReadOnlyList<DailyBar>> GetDailyBarsAsync(string symbol, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken) =>
        throw error;

    public Task<MarketAsset> GetAssetAsync(string symbol, CancellationToken cancellationToken) => throw error;
}

/// <summary>The run's artifacts and start time, as the host's inputs source would read them.</summary>
internal sealed class FakeInputs(Dictionary<string, string> artifacts, DateTimeOffset? started = null) : IMarketsInputsSource
{
    /// <summary>The run's start, which a rule declaring <c>run</c> reads (<see cref="MarketsRuleHarness"/>).</summary>
    public DateTimeOffset? Started => started;

    public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
        Task.FromResult(artifacts.GetValueOrDefault(artifactKey));

    public Task<DateTimeOffset?> ReadRunStartAsync(Guid runId, CancellationToken cancellationToken) => Task.FromResult(started);
}

internal sealed class Clock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class Contexts
{
    public static StageHandlerContext Handler(string stage, FactBag? facts = null) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), stage, facts ?? FactBag.Empty);

    public static GuardContext Guard(string stage, StageOutputFact? output = null) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), stage, ApprovalMode.Advisory, output is null ? FactBag.Empty : FactBag.Empty.With(output));

    /// <summary>The run's artifacts after <c>snapshot</c> (request, snapshot and the pinned project artifacts).</summary>
    public static Dictionary<string, string> Run() => new()
    {
        [MarketsArtifacts.ResearchRequest] = S.Request(),
        [MarketsArtifacts.PriceSnapshot] = S.Snapshot(),
        [MarketsArtifacts.DeskProfile] = S.DeskProfile,
        [MarketsArtifacts.Portfolio] = S.Portfolio,
    };
}

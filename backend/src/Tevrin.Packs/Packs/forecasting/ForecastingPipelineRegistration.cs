using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-407–FR-416: the forecasting desk pack in the host. <see cref="OfficialPacks"/> registers its folder (its definitions, schemas and prompts); this class (FR-579)
/// binds its guards and handlers by name, implements what they read besides the engine's facts
/// (<see cref="ForecastingInputsSource"/>). The market data, FR-408's read-only Polymarket adapter as the pack's
/// <see cref="IPredictionMarketSource"/>, lives in Tevrin.Infrastructure and the host binds it. Its agent stages run on the generic agent stage job with the generic
/// hooks. Nothing is external: the pack has no tools and no external handlers, and the desk never bets (D-0.9.0-18).
/// FR-518 (1.0.0): the market-open veto, the combine computation and the spread rule are the pack's rules, which the engine
/// runs itself; only the units that stay compiled are bound here.
/// </summary>
public sealed class ForecastingPipelineRegistration : IPackServices
{
    public string PackId => ForecastingPack.PackId;

    public void AddServices(IServiceCollection services)
    {
        services.AddScoped<IForecastingInputsSource, ForecastingInputsSource>();

        services.AddPipelineGuard<NewsGroundingGuard>(ForecastingGuardNames.NewsGrounding);

        services.AddPipelineStageHandler<MarketSnapshotHandler>(ForecastingHandlerNames.MarketSnapshot);
        services.AddPipelineStageHandler<MarketPriceHandler>(ForecastingHandlerNames.MarketPrice);
        services.AddPipelineStageHandler<ResolveHandler>(ForecastingHandlerNames.Resolve);
        services.AddPipelineStageHandler<CalibrationStatsHandler>(ForecastingHandlerNames.CalibrationStats);
    }
}

/// <summary>
/// FR-407: the forecasting guards' and handlers' reads: a run's newest current plain version of an artifact (no variant,
/// follow-up output or map item; not superseded, invalidated, rejected or corrupted, a failed integrity check counting as
/// corrupted, FR-20).
/// </summary>
public sealed class ForecastingInputsSource(IEngineDbContext db) : PackInputsSource(db), IForecastingInputsSource
{
    public async Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactKey);
        var run = await FindRunAsync(runId, cancellationToken);
        return run is null ? null : (await CurrentAsync(run, artifactKey, cancellationToken))?.Content;
    }

}

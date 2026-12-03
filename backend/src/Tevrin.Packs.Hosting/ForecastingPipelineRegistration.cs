using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Pack.Forecasting;

namespace Tevrin.Packs.Hosting;

/// <summary>
/// FR-407–FR-416: the forecasting desk pack in the host. It registers the pack (its definitions, schemas and prompts),
/// binds its guards and handlers by name, implements what they read besides the engine's facts
/// (<see cref="ForecastingInputsSource"/>). The market data, FR-408's read-only Polymarket adapter as the pack's
/// <see cref="IPredictionMarketSource"/>, lives in Tevrin.Infrastructure and the host binds it. Its agent stages run on the generic agent stage job with the generic
/// hooks. Nothing is external: the pack has no tools and no external handlers, and the desk never bets (D-0.9.0-18).
/// </summary>
internal static class ForecastingPipelineRegistration
{
    public static IServiceCollection AddForecastingPipelines(this IServiceCollection services)
    {
        services.AddPipelinePack<ForecastingPack>();
        services.AddScoped<IForecastingInputsSource, ForecastingInputsSource>();

        services.AddPipelineGuard<MarketOpenGuard>(ForecastingGuardNames.MarketOpen);
        services.AddPipelineGuard<NewsGroundingGuard>(ForecastingGuardNames.NewsGrounding);
        services.AddPipelineGuard<SpreadGuard>(ForecastingGuardNames.Spread);

        services.AddPipelineStageHandler<MarketSnapshotHandler>(ForecastingHandlerNames.MarketSnapshot);
        services.AddPipelineStageHandler<MarketPriceHandler>(ForecastingHandlerNames.MarketPrice);
        services.AddPipelineStageHandler<CombineHandler>(ForecastingHandlerNames.Combine);
        services.AddPipelineStageHandler<ResolveHandler>(ForecastingHandlerNames.Resolve);
        services.AddPipelineStageHandler<CalibrationStatsHandler>(ForecastingHandlerNames.CalibrationStats);
        return services;
    }
}

/// <summary>
/// FR-407: the forecasting guards' and handlers' reads: a run's newest current plain version of an artifact (no variant,
/// follow-up output or map item; not superseded, invalidated, rejected or corrupted, a failed integrity check counting as
/// corrupted, FR-20), and the run's start time (§4.93 O3).
/// </summary>
public sealed class ForecastingInputsSource(IEngineDbContext db) : PackInputsSource(db), IForecastingInputsSource
{
    public async Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactKey);
        var run = await FindRunAsync(runId, cancellationToken);
        return run is null ? null : (await CurrentAsync(run, artifactKey, cancellationToken))?.Content;
    }

    public async Task<DateTimeOffset?> ReadRunStartAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await Db.PipelineRuns.AsNoTracking()
            .Where(r => r.Id == context.RunId && r.ProjectId == context.ProjectId)
            .Select(r => (DateTimeOffset?)r.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }
}

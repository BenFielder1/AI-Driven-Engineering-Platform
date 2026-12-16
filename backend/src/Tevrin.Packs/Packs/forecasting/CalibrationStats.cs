using System.Text.Json;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Forecasting;

/// <summary>§4.96: a group's count and mean Brier score (<c>null</c> when it's empty).</summary>
public sealed record BrierMean(int N, decimal? MeanBrier, decimal Sum)
{
    public static BrierMean Of(IEnumerable<decimal> scores)
    {
        var list = scores.ToList();
        return new BrierMean(
            list.Count,
            list.Count == 0 ? null : ForecastingNumbers.Round(list.Sum() / list.Count, CalibrationStatsRules.Places),
            list.Sum());
    }

    /// <summary>The mean before rounding, for <c>skill</c>.</summary>
    public decimal? Unrounded => N == 0 ? null : Sum / N;
}

/// <summary>§4.96: one tenth of the desk's predictions, <c>[From, From + 0.1)</c> (the last includes 1.0).</summary>
public sealed record CalibrationBucket(decimal From, int N, decimal MeanPrediction, decimal HitRate);

/// <summary>§4.96: <c>calibration_stats</c>.</summary>
public sealed record CalibrationStats(
    int Resolved,
    int Unresolved,
    IReadOnlyList<(string Agent, BrierMean Mean)> Forecasters,
    BrierMean Desk,
    BrierMean Market,
    decimal? Skill,
    IReadOnlyList<CalibrationBucket> Buckets)
{
    public string ToJson() => MarketSnapshotRules.Write(w =>
    {
        w.WriteNumber("resolved", Resolved);
        w.WriteNumber("unresolved", Unresolved);
        w.WriteStartObject("forecasters");
        foreach (var (agent, mean) in Forecasters)
        {
            WriteMean(w, agent, mean);
        }

        w.WriteEndObject();
        WriteMean(w, "desk", Desk);
        WriteMean(w, "market", Market);
        if (Skill is { } skill)
        {
            w.WriteNumber("skill", skill);
        }
        else
        {
            w.WriteNull("skill");
        }

        w.WriteStartArray("buckets");
        foreach (var bucket in Buckets)
        {
            w.WriteStartObject();
            w.WriteNumber("from", bucket.From);
            w.WriteNumber("to", bucket.From + 0.1m);
            w.WriteNumber("n", bucket.N);
            w.WriteNumber("meanPrediction", bucket.MeanPrediction);
            w.WriteNumber("hitRate", bucket.HitRate);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    });

    private static void WriteMean(Utf8JsonWriter w, string name, BrierMean mean)
    {
        w.WriteStartObject(name);
        w.WriteNumber("n", mean.N);
        if (mean.MeanBrier is { } value)
        {
            w.WriteNumber("meanBrier", value);
        }
        else
        {
            w.WriteNull("meanBrier");
        }

        w.WriteEndObject();
    }
}

/// <summary>
/// FR-416, §4.96: the pure calibration stats over the completed <c>forecast</c> runs' current declared scores. Only runs
/// with current scores count as resolved. Means use decimal arithmetic and round half up to 4 places; <c>skill</c> is
/// 1 − desk mean ÷ market mean from the unrounded means, to 3 places (<c>null</c> when either n is 0 or the market mean
/// is 0); the buckets hold the desk's predictions in tenths, leaving empty ones out.
/// </summary>
public static class CalibrationStatsRules
{
    public const int Places = 4;

    public const int SkillPlaces = 3;

    /// <summary><paramref name="runs"/> is each run's current declared scores (empty for an unresolved run).</summary>
    public static CalibrationStats Compute(IReadOnlyList<IReadOnlyList<RunOutcome>> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var resolved = runs.Where(r => r.Count > 0).ToList();
        var all = resolved.SelectMany(r => r).ToList();

        var forecasters = all
            .Where(o => o.Metric == ForecastingMetrics.Forecasters && !string.IsNullOrEmpty(o.Branch))
            .GroupBy(o => o.Branch!, StringComparer.Ordinal)
            .OrderBy(g => Rank(g.Key)).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, BrierMean.Of(g.Select(o => ForecastingNumbers.FromScore(o.Score)))))
            .ToList();
        var desk = all.Where(o => o.Metric == ForecastingMetrics.Desk).ToList();
        var deskMean = BrierMean.Of(desk.Select(o => ForecastingNumbers.FromScore(o.Score)));
        var marketMean = BrierMean.Of(all.Where(o => o.Metric == ForecastingMetrics.Market).Select(o => ForecastingNumbers.FromScore(o.Score)));
        decimal? skill = deskMean.Unrounded is { } d && marketMean.Unrounded is { } m && m != 0
            ? ForecastingNumbers.Round(1 - (d / m), SkillPlaces)
            : null;

        var buckets = desk
            .Where(o => o.Prediction is not null)
            .Select(o => (Prediction: ForecastingNumbers.FromScore(o.Prediction!.Value), Hit: ForecastingNumbers.FromScore(o.Value)))
            .GroupBy(p => Math.Clamp((int)Math.Floor(p.Prediction * 10), 0, 9))
            .OrderBy(g => g.Key)
            .Select(g => new CalibrationBucket(
                new decimal(g.Key, 0, 0, false, 1),
                g.Count(),
                ForecastingNumbers.Round(g.Sum(p => p.Prediction) / g.Count(), Places),
                ForecastingNumbers.Round(g.Sum(p => p.Hit) / g.Count(), Places)))
            .ToList();

        return new CalibrationStats(resolved.Count, runs.Count - resolved.Count, forecasters, deskMean, marketMean, skill, buckets);
    }

    private static int Rank(string agent)
    {
        for (var i = 0; i < ForecastingAgents.Forecasters.Count; i++)
        {
            if (string.Equals(ForecastingAgents.Forecasters[i], agent, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return ForecastingAgents.Forecasters.Count;
    }
}

/// <summary>
/// FR-416: <c>forecasting.calibration-stats</c>. It reads the stage's <c>from_runs</c> list of completed <c>forecast</c>
/// runs' <c>consensus</c> with their current declared outcomes (a <see cref="RunsInputFact"/>), and completes with
/// <c>calibration_stats</c>.
/// </summary>
public sealed class CalibrationStatsHandler : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<RunsInputFact>()?.For(ForecastingPack.ForecastPipelineId, ForecastingArtifacts.Consensus) is not { } list)
        {
            return Task.FromResult(ForecastingResults.Failed("forecasting.calibration-stats: the stage has no consensus list."));
        }

        var runs = list.Items.Select(i => i.Outcomes ?? []).ToList();
        return Task.FromResult(ForecastingResults.Completed(CalibrationStatsRules.Compute(runs).ToJson()));
    }
}

using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Forecasting;

/// <summary>§4.94: the combined forecast (<c>consensus</c>).</summary>
public sealed record Consensus(
    decimal Probability, decimal Spread, decimal Edge, string Stance, bool Disagreement, IReadOnlyList<BranchForecast> Branches)
{
    public string ToJson() => MarketSnapshotRules.Write(w =>
    {
        w.WriteNumber("probability", Probability);
        w.WriteNumber("spread", Spread);
        w.WriteNumber("edge", Edge);
        w.WriteString("stance", Stance);
        w.WriteBoolean("disagreement", Disagreement);
        w.WriteStartArray("branches");
        foreach (var branch in Branches)
        {
            w.WriteStartObject();
            w.WriteString("agent", branch.Agent);
            w.WriteNumber("probability", branch.Probability);
            w.WriteString("confidence", branch.Confidence);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    });
}

/// <summary>
/// FR-414, §4.94: the pure combine rules. With the branch probabilities in agent order (base-rate, news, skeptic), in
/// decimal arithmetic, rounding half up to 3 places: <c>probability</c> is their mean, <c>spread</c> is max − min,
/// <c>edge</c> is <c>probability</c> − the Yes price, <c>stance</c> is <c>above_market</c> at an edge ≥ 0.05,
/// <c>below_market</c> at ≤ −0.05 and else <c>in_line</c>, and <c>disagreement</c> is a spread ≥ 0.25.
/// </summary>
public static class CombineRules
{
    public const int Places = 3;

    /// <summary>§4.94 (Q6): the spread from which the forecasters disagree.</summary>
    public const decimal DisagreementSpread = 0.25m;

    /// <summary>§4.94 (Q6): the edge from which the desk is above or below the market.</summary>
    public const decimal StanceBand = 0.05m;

    public const string AboveMarket = "above_market";

    public const string BelowMarket = "below_market";

    public const string InLine = "in_line";

    /// <summary>The branches in agent order: the three forecasters first, as <see cref="ForecastingAgents.Forecasters"/>
    /// lists them, then any other label in the order given.</summary>
    public static IReadOnlyList<BranchForecast> InAgentOrder(IEnumerable<BranchForecast> branches) =>
        [.. branches.Select((b, i) => (b, i))
            .OrderBy(x => Rank(x.b.Agent))
            .ThenBy(x => x.i)
            .Select(x => x.b)];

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

    public static Consensus Combine(IReadOnlyList<BranchForecast> branches, decimal yesPrice)
    {
        ArgumentNullException.ThrowIfNull(branches);
        if (branches.Count == 0)
        {
            throw new FormatException("there are no forecasts to combine.");
        }

        var ordered = InAgentOrder(branches);
        var probabilities = ordered.Select(b => b.Probability).ToList();
        var probability = ForecastingNumbers.Round(probabilities.Sum() / probabilities.Count, Places);
        var spread = ForecastingNumbers.Round(probabilities.Max() - probabilities.Min(), Places);
        var edge = ForecastingNumbers.Round(probability - yesPrice, Places);
        var stance = edge >= StanceBand ? AboveMarket : edge <= -StanceBand ? BelowMarket : InLine;
        return new Consensus(probability, spread, edge, stance, spread >= DisagreementSpread, ordered);
    }

    /// <summary>§4.94: the spread guard's warning, <c>S1: forecasters disagree by &lt;spread&gt; (&lt;min&gt;–&lt;max&gt;)</c>,
    /// or <c>null</c> below <see cref="DisagreementSpread"/>.</summary>
    public static string? SpreadWarning(IReadOnlyList<BranchForecast> branches)
    {
        ArgumentNullException.ThrowIfNull(branches);
        if (branches.Count == 0)
        {
            return null;
        }

        var (min, max) = (branches.Min(b => b.Probability), branches.Max(b => b.Probability));
        var spread = ForecastingNumbers.Round(max - min, Places);
        return spread >= DisagreementSpread
            ? $"S1: forecasters disagree by {ForecastingNumbers.Display(spread)} ({ForecastingNumbers.Display(min)}–{ForecastingNumbers.Display(max)})"
            : null;
    }

    /// <summary>The forecasts of an aggregate list (FR-346), each item labelled with its forecaster's agent key.</summary>
    public static IReadOnlyList<BranchForecast> Read(AggregateListFact list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Items.Select(i => BranchForecast.Read(i.Label, i.Content))];
    }
}

/// <summary>
/// FR-414: <c>forecasting.combine</c>, the aggregate handler on <c>combine</c>. It reads every forecaster's
/// <c>forecast</c> (the engine's aggregate list) and the run's <c>market_price</c>, and completes with the deterministic
/// <c>consensus</c>.
/// </summary>
public sealed class CombineHandler(IForecastingInputsSource inputs) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<AggregateListFact>() is not { } list)
        {
            return ForecastingResults.Failed("forecasting.combine: the stage has no forecast list.");
        }

        var price = await inputs.ReadArtifactAsync(context.RunId, ForecastingArtifacts.MarketPrice, cancellationToken).ConfigureAwait(false);
        if (price is null)
        {
            return ForecastingResults.Failed("forecasting.combine: the run has no market_price.");
        }

        try
        {
            return ForecastingResults.Completed(CombineRules.Combine(CombineRules.Read(list), MarketPrice.Read(price).YesPrice).ToJson());
        }
        catch (FormatException e)
        {
            return ForecastingResults.Failed("forecasting.combine: " + e.Message);
        }
    }
}

/// <summary>FR-414, FR-346: <c>forecasting.spread</c>, <c>combine</c>'s disagreement guard. Its <c>S1</c> warning is
/// stored on the stage execution and never fails the stage.</summary>
public sealed class SpreadGuard : IGuard
{
    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<AggregateListFact>() is not { } list)
        {
            return Task.FromResult(GuardResult.Pass);
        }

        try
        {
            return Task.FromResult(CombineRules.SpreadWarning(CombineRules.Read(list)) is { } warning ? GuardResult.Fail(warning) : GuardResult.Pass);
        }
        catch (FormatException)
        {
            // An unreadable forecast fails combine itself; the warning has nothing to add.
            return Task.FromResult(GuardResult.Pass);
        }
    }
}

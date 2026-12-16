using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-414, §4.94: <c>forecasting.combine</c> and the <c>forecasting.spread</c> guard, from examples A and B; since
/// 1.0.0 the <c>combine</c> computation and the <c>spread</c> rule (FR-518, invoked through
/// <see cref="ForecastingRuleHarness"/>).</summary>
public class CombineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AggregateListFact List(params decimal[] probabilities) =>
        new([.. ForecastingAgents.Forecasters.Zip(probabilities, (agent, p) => new AggregateItem(agent, S.Forecast(p)))]);

    private static AggregateListFact Branches(params decimal[] probabilities) => List(probabilities);

    [Fact]
    public void FR414_example_A_gives_0_627_spread_0_160_edge_0_147_above_market_and_no_warning()
    {
        var consensus = ForecastingRuleHarness.Combine(Branches(S.ExampleA), S.YesPrice);

        Assert.Equal(S.ConsensusA, consensus.ToJson());
        Assert.Null(ForecastingRuleHarness.SpreadWarning(Branches(S.ExampleA)));
    }

    [Fact]
    public void FR414_example_B_gives_0_507_spread_0_420_and_the_S1_warning()
    {
        var consensus = ForecastingRuleHarness.Combine(Branches(S.ExampleB), S.YesPrice);

        Assert.Equal((0.507m, 0.420m, true), (consensus.Probability, consensus.Spread, consensus.Disagreement));
        Assert.Equal("0.420", consensus.Spread.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(S.SpreadWarningB, ForecastingRuleHarness.SpreadWarning(Branches(S.ExampleB)));
    }

    [Theory]
    [InlineData(0.53, "above_market")]
    [InlineData(0.52, "in_line")]
    [InlineData(0.44, "in_line")]
    [InlineData(0.43, "below_market")]
    public void FR414_the_stance_band_is_plus_or_minus_0_05(double probability, string stance)
    {
        var p = (decimal)probability;

        Assert.Equal(stance, ForecastingRuleHarness.Combine(Branches(p, p, p), S.YesPrice).Stance);
    }

    [Fact]
    public void FR414_a_spread_of_exactly_0_25_disagrees_and_rounding_is_half_up()
    {
        Assert.True(ForecastingRuleHarness.Combine(Branches(0.40m, 0.65m, 0.50m), 0.5m).Disagreement);
        Assert.Equal("S1: forecasters disagree by 0.25 (0.40–0.65)", ForecastingRuleHarness.SpreadWarning(Branches(0.40m, 0.65m, 0.50m)));
        Assert.False(ForecastingRuleHarness.Combine(Branches(0.40m, 0.649m, 0.50m), 0.5m).Disagreement);

        // (0.1 + 0.2 + 0.2) / 3 = 0.1666…; (0.3335 + 0.3335 + 0.3335) / 3 = 0.3335 → 0.334 (half up).
        Assert.Equal(0.167m, ForecastingRuleHarness.Combine(Branches(0.1m, 0.2m, 0.2m), 0.5m).Probability);
        Assert.Equal(0.334m, ForecastingRuleHarness.Combine(Branches(0.3335m, 0.3335m, 0.3335m), 0.5m).Probability);
    }

    [Fact]
    public void FR414_branches_are_in_agent_order_whatever_order_they_arrive_in()
    {
        var reversed = new AggregateListFact([.. List(S.ExampleA).Items.Reverse()]);

        Assert.Equal(S.ConsensusA, ForecastingRuleHarness.Combine(reversed, S.YesPrice).ToJson());
    }

    [Fact]
    public async Task FR414_the_handler_reads_the_list_and_the_price_and_the_guard_warns_without_failing_the_stage()
    {
        var inputs = new FakeInputs(new() { [ForecastingArtifacts.MarketPrice] = MarketSnapshotRules.PriceJson(S.Market(), S.EndDate) });
        var context = new StageHandlerContext(Guid.CreateVersion7(), Guid.CreateVersion7(), "combine", FactBag.Empty.With(List(S.ExampleA)));

        var done = await ForecastingRuleHarness.Handler(ForecastingRules.Combine, inputs).ExecuteAsync(context, Ct);
        Assert.Equal((StageHandlerOutcome.Completed, S.ConsensusA), (done.Outcome, done.Output));

        var noPrice = await ForecastingRuleHarness.Handler(ForecastingRules.Combine, new FakeInputs([])).ExecuteAsync(context, Ct);
        Assert.Equal("forecasting.combine: the run has no market_price.", noPrice.Message);

        GuardContext Guard(AggregateListFact list) => new(Guid.CreateVersion7(), Guid.CreateVersion7(), "combine", ApprovalMode.Autonomous, FactBag.Empty.With(list));
        Assert.True((await ForecastingRuleHarness.Guard(ForecastingRules.Spread, new FakeInputs([])).EvaluateAsync(Guard(List(S.ExampleA)), Ct)).Ok);
        Assert.Equal([S.SpreadWarningB], (await ForecastingRuleHarness.Guard(ForecastingRules.Spread, new FakeInputs([])).EvaluateAsync(Guard(List(S.ExampleB)), Ct)).Reasons);
    }
}

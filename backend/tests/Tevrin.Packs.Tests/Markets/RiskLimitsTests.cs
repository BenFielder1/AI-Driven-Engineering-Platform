using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>FR-424, §4.99: <c>markets.risk-limits</c> (K1–K5). FR-621 (1.1.0): the <c>risk-limits</c> rule, run as the
/// engine runs it where the old guard name is; the proposal and the desk profile are written as their JSON.</summary>
public class RiskLimitsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DeskProfile Desk = DeskProfile.Read(S.DeskProfile);

    private static readonly Portfolio Book = Portfolio.Read(S.Portfolio);

    private static Proposal Make(ProposalAction action, decimal size, decimal? stop = 10, int conviction = 4) =>
        new(action, size, stop, 30, 0.65m, conviction, "t", "i", "r");

    private static string Json(Proposal p) => new System.Text.Json.Nodes.JsonObject
    {
        ["action"] = Proposal.Wire(p.Action),
        ["sizePct"] = p.SizePct,
        ["stopPct"] = p.StopPct,
        ["horizonDays"] = p.HorizonDays,
        ["upProbability"] = p.UpProbability,
        ["conviction"] = p.Conviction,
        ["thesis"] = p.Thesis,
        ["invalidation"] = p.Invalidation,
        ["rationale"] = p.Rationale,
    }.ToJsonString();

    private static string Json(DeskProfile d) => new System.Text.Json.Nodes.JsonObject
    {
        ["maxPositionPct"] = d.MaxPositionPct,
        ["maxSectorPct"] = d.MaxSectorPct,
        ["allowShort"] = d.AllowShort,
        ["minConviction"] = d.MinConviction,
    }.ToJsonString();

    private static IReadOnlyList<string> Check(string proposal, string request, string? desk, string? portfolio = S.Portfolio)
    {
        var artifacts = new Dictionary<string, string> { [MarketsArtifacts.ResearchRequest] = request };
        if (desk is not null)
        {
            artifacts[MarketsArtifacts.DeskProfile] = desk;
        }

        if (portfolio is not null)
        {
            artifacts[MarketsArtifacts.Portfolio] = portfolio;
        }

        var result = MarketsRuleHarness.Guard(MarketsRules.RiskLimits, new FakeInputs(artifacts))
            .EvaluateAsync(Contexts.Guard("propose", new StageOutputFact(MarketsArtifacts.Proposal, ArtifactFormat.Json, proposal)), Ct).GetAwaiter().GetResult();
        return result.Ok ? [] : result.Reasons;
    }

    private static IReadOnlyList<string> Check(Proposal proposal, string symbol = S.Symbol, DeskProfile? desk = null) =>
        Check(Json(proposal), S.Request(symbol), Json(desk ?? Desk));

    [Fact]
    public void FR424_example_attempt_1_buy_8_is_K1_and_K2_and_attempt_2_buy_4_passes()
    {
        Assert.Equal(S.ProposalFindings, Check(S.ProposalAttemptOne, S.Request(), S.DeskProfile));
        Assert.Empty(Check(S.Proposal, S.Request(), S.DeskProfile));
    }

    [Fact]
    public void FR424_K1_counts_what_is_already_held_of_the_symbol()
    {
        Assert.Equal(
            ["K1: size 3% plus the 3% already held is 6%, over the 5% limit", "K2: tech would be 24%, over 23%"],
            Check(Make(ProposalAction.Buy, 3), "AAPL", Desk with { MaxSectorPct = 23 }));
        Assert.Equal(["K1: size 3% plus the 3% already held is 6%, over the 5% limit"], Check(Make(ProposalAction.Buy, 3), "AAPL"));
    }

    [Theory]
    [InlineData(null, "K3: a buy needs stopPct 1–25")]
    [InlineData(30.0, "K3: stopPct 30 is outside 1–25")]
    [InlineData(0.5, "K3: stopPct 0.5 is outside 1–25")]
    public void FR424_K3_a_buy_needs_a_stop_of_1_to_25(double? stop, string finding)
    {
        Assert.Equal([finding], Check(Make(ProposalAction.Buy, 2, (decimal?)stop)));
    }

    [Fact]
    public void FR424_K4_hold_and_avoid_have_size_0_and_low_conviction_must_hold_or_avoid()
    {
        Assert.Equal(["K4: hold has size 2%; hold and avoid have size 0"], Check(Make(ProposalAction.Hold, 2, null)));
        Assert.Empty(Check(Make(ProposalAction.Avoid, 0, null, conviction: 1)));
        Assert.Equal(["K4: conviction 2 is below the desk's 3, so the action must be hold or avoid"], Check(Make(ProposalAction.Buy, 2, conviction: 2)));
    }

    [Fact]
    public void FR424_K5_a_short_needs_allowShort()
    {
        Assert.Equal(["K5: short needs allowShort on the desk profile"], Check(Make(ProposalAction.ShortSide, 2)));
        Assert.Empty(Check(Make(ProposalAction.ShortSide, 2), desk: Desk with { AllowShort = true }));
    }

    [Fact]
    public void FR424_the_desk_profile_defaults_are_5_25_no_shorts_and_conviction_3()
    {
        Assert.Equal((5m, 25m, false, 3), (DeskProfile.Read("{}").MaxPositionPct, DeskProfile.Read("{}").MaxSectorPct, DeskProfile.Read("{}").AllowShort, DeskProfile.Read("{}").MinConviction));

        // FR-621: the rule applies them to an empty profile and to none (6% is over 5; a short needs allowShort).
        var six = Json(Make(ProposalAction.ShortSide, 6, conviction: 3));
        string[] expected = ["K1: size 6% is over the 5% limit", "K5: short needs allowShort on the desk profile"];
        Assert.Equal(expected, Check(six, S.Request(), "{}", portfolio: null));
        Assert.Equal(expected, Check(six, S.Request(), null, portfolio: null));
        Assert.Equal(["K4: conviction 2 is below the desk's 3, so the action must be hold or avoid"], Check(Json(Make(ProposalAction.Buy, 1, conviction: 2)), S.Request(), null, null));
    }

    [Fact]
    public async Task FR424_the_guard_reads_the_pinned_limits_and_the_request()
    {
        var guard = MarketsRuleHarness.Guard(MarketsRules.RiskLimits, new FakeInputs(Contexts.Run()));

        var first = await guard.EvaluateAsync(Contexts.Guard("propose", new StageOutputFact(MarketsArtifacts.Proposal, ArtifactFormat.Json, S.ProposalAttemptOne)), Ct);
        var second = await guard.EvaluateAsync(Contexts.Guard("propose", new StageOutputFact(MarketsArtifacts.Proposal, ArtifactFormat.Json, S.Proposal)), Ct);

        Assert.False(first.Ok);
        Assert.Equal(S.ProposalFindings, first.Reasons);
        Assert.True(second.Ok);
    }

    [Fact]
    public async Task FR424_FR621_an_unknown_action_or_a_malformed_input_fails_the_check_with_its_cause()
    {
        Assert.Equal(
            ["markets.risk-limits: proposal has action 'sell'; use buy, short, hold or avoid."],
            Check("""{ "action": "sell", "sizePct": 1 }""", S.Request(), S.DeskProfile));
        Assert.StartsWith("markets.risk-limits: desk_profile", Assert.Single(Check(S.Proposal, S.Request(), "{ nope")), StringComparison.Ordinal);
        Assert.Equal(["markets.risk-limits: the run has no research_request."], (await MarketsRuleHarness.Guard(MarketsRules.RiskLimits, new FakeInputs([]))
            .EvaluateAsync(Contexts.Guard("propose", new StageOutputFact(MarketsArtifacts.Proposal, ArtifactFormat.Json, S.Proposal)), Ct)).Reasons);
    }

    [Fact]
    public void FR424_FR621_the_sector_matches_ignoring_case_and_the_symbol_after_trimming_and_upper_casing()
    {
        var book = """{ "positions": [ { "symbol": " nvda ", "sector": "TECH", "valuePct": 4 } ] }""";

        Assert.Equal(
            ["K1: size 2% plus the 4% already held is 6%, over the 5% limit", "K2: tech would be 6%, over 5%"],
            Check(Json(Make(ProposalAction.Buy, 2)), S.Request(), Json(Desk with { MaxSectorPct = 5 }), book));
    }
}

using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>FR-423, §4.98: <c>markets.case-grounding</c> (C1–C3).</summary>
public class CaseGroundingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>§4.98's example snapshot: only <c>pctFromSma50</c> 7.2 matters.</summary>
    private static readonly PriceSnapshot Example = new(
        "NVDA", MarketAsset.UsEquity, true, 60, 100m, S.EntryDate,
        new Dictionary<string, decimal>(StringComparer.Ordinal) { ["pctFromSma50"] = 7.2m, ["return20d"] = -2.8m });

    private static readonly ResearchRequest Request = ResearchRequest.Read(S.Request());

    private static IReadOnlyList<string> Check(GroundedKind kind, IReadOnlyList<GroundedPoint>? other, params GroundedPoint[] points) =>
        CaseGroundingRules.Check(points, kind, Example, Request, other, "bull");

    private static GroundedPoint P(string text, params string[] refs) => new(text, refs);

    [Fact]
    public void FR423_example_9_percent_is_C2_and_7_2_percent_passes_because_50_day_is_a_window()
    {
        Assert.Equal(
            ["C2: points[0] states \"9\", which isn't in its refs"],
            Check(GroundedKind.Scan, null, P("Trades 9% above its 50-day average", "price:pctFromSma50")));
        Assert.Empty(Check(GroundedKind.Scan, null, P("Trades 7.2% above its 50-day average", "price:pctFromSma50")));
    }

    [Fact]
    public void FR423_C1_every_ref_exists()
    {
        Assert.Equal(
            [
                "C1: points[0] cites \"price:sma50\", which isn't a numeric price_snapshot field",
                "C1: points[0] cites \"news:n9\", which isn't a news item in the request",
                "C1: points[0] cites \"chart:1\", which isn't a price:, news: or case: ref",
            ],
            Check(GroundedKind.Case, null, P("No numbers", "price:sma50", "news:n9", "chart:1")));
    }

    [Fact]
    public void FR423_C3_a_point_needs_a_ref_and_C2_takes_news_numbers_and_a_fields_size()
    {
        Assert.Equal(["C3: points[0] has no refs"], Check(GroundedKind.Scan, null, P("Up 35%")));
        Assert.Empty(Check(GroundedKind.Case, null, P("Revenue rose 35% and the stock fell 2.8% over 20 days", "news:n1", "price:return20d")));
    }

    [Fact]
    public void FR423_only_a_rebuttal_cites_the_other_case_whose_point_adds_its_numbers()
    {
        GroundedPoint[] bull = [P("The last close of 100 is 7.2% above its 50-day average", "price:lastClose")];

        Assert.Empty(Check(GroundedKind.Rebuttal, bull, P("A close of 100 is stretched", "case:1")));
        Assert.Equal(["C1: points[0] cites \"case:2\", but the bull case has 1 points"], Check(GroundedKind.Rebuttal, bull, P("Stretched", "case:2")));
        Assert.Equal(
            ["C1: points[0] cites \"case:1\", but only a rebuttal may cite the other side's case", "C2: points[0] states \"100\", which isn't in its refs"],
            Check(GroundedKind.Case, bull, P("A close of 100", "case:1")));
    }

    [Fact]
    public void FR423_the_flow_samples_pass_and_the_first_scan_fails_with_its_finding()
    {
        var snapshot = PriceSnapshot.Read(S.Snapshot());
        IReadOnlyList<string> Points(string json, string key, GroundedKind kind, string? other = null) => CaseGroundingRules.Check(
            GroundedPoint.ReadPoints(json, key), kind, snapshot, Request, other is null ? null : GroundedPoint.ReadPoints(other, "case"));

        Assert.Equal([S.ScanFinding], Points(S.ScanAttemptOne, MarketsArtifacts.Scan, GroundedKind.Scan));
        Assert.Empty(Points(S.Scan, MarketsArtifacts.Scan, GroundedKind.Scan));
        Assert.Empty(Points(S.BullCase, MarketsArtifacts.BullCase, GroundedKind.Case));
        Assert.Empty(Points(S.BearCase, MarketsArtifacts.BearCase, GroundedKind.Case));
        Assert.Empty(Points(S.BullRebuttal, MarketsArtifacts.BullRebuttal, GroundedKind.Rebuttal, S.BearCase));
        Assert.Empty(Points(S.BearRebuttal, MarketsArtifacts.BearRebuttal, GroundedKind.Rebuttal, S.BullCase));
    }

    [Fact]
    public async Task FR423_the_guard_checks_a_rebuttal_against_the_other_sides_case()
    {
        var run = Contexts.Run();
        run[MarketsArtifacts.BearCase] = S.BearCase;
        var guard = new CaseGroundingGuard(new FakeInputs(run));

        var passed = await guard.EvaluateAsync(
            Contexts.Guard("bull_rebut", new StageOutputFact(MarketsArtifacts.BullRebuttal, ArtifactFormat.Json, S.BullRebuttal)), Ct);
        var failed = await guard.EvaluateAsync(
            Contexts.Guard("scan", new StageOutputFact(MarketsArtifacts.Scan, ArtifactFormat.Json, S.ScanAttemptOne)), Ct);

        Assert.True(passed.Ok, string.Join("; ", passed.Reasons));
        Assert.Equal([S.ScanFinding], failed.Reasons);
    }
}

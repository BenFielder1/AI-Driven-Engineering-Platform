using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule beyond the tests' own inputs): the converted rules give what the 0.9.0 code gave on
/// many generated inputs a real run can produce, edge cases included (numbers written with trailing zeros or an exponent, a
/// horizon written 30.0, a summary of exactly 2,000 and 2,001 characters, text that needs escaping, a symbol to trim, too
/// few bars, a missing lastClose). <see cref="Oracle090"/> is the 0.9.0 code (<c>PriceSnapshotRules.Universe</c>,
/// <c>RecordRules</c>), kept here as the oracle only; it reads the artefacts with the pack's readers, which are 0.9.0's,
/// unchanged. The last two tests pin why case grounding and the risk limits stay compiled (<see cref="MarketsRules"/>).
/// </summary>
public class MarketsParityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static T Pick<T>(Random random, params T[] items) => items[random.Next(items.Length)];

    [Fact]
    public void FR518_universe_finds_what_0_9_0_found()
    {
        var random = new Random(422);
        string?[] profiles =
        [
            null, "{}", S.DeskProfile, """{ "restricted": [] }""", """{ "restricted": ["NVDA", "BRK.B"] }""",
            """{ "restricted": [" gme ", "", 7, "nvda"] }""", """{ "maxPositionPct": 5, "restricted": ["GME", "GME"] }""",
        ];
        for (var i = 0; i < 600; i++)
        {
            var symbol = Pick(random, "NVDA", "GME", " gme ", "brk.b", "BRK.B", string.Empty, "  ", "ﬀ", "Straße");
            var asset = new MarketAsset(symbol, "n", "e", Pick(random, MarketAsset.UsEquity, "crypto", string.Empty, "US_EQUITY", "us_equity "), random.Next(4) != 0);
            var snapshot = PriceSnapshotRules.SnapshotJson(asset, S.History.Skip(random.Next(0, S.History.Count + 1)), S.Start);
            var profile = Pick(random, profiles);

            Assert.Equal(Oracle090.Universe(snapshot, profile), MarketsRuleHarness.Universe(snapshot, profile));
        }
    }

    [Fact]
    public void FR518_record_writes_the_0_9_0_decision_record_byte_for_byte()
    {
        var random = new Random(425);
        string[] sizes = ["4", "4.0", "4.50", "1e1", "2.5E0", "0", "0.000", "-0", "-0.0", "100", "0.125"];
        string[] stops = ["10", "10.0", "0.5", "25", "1E1"];
        string[] horizons = ["30", "30.0", "1", "365", "3e1"];
        string[] probabilities = ["0.65", "0.650", "0.5", "0.01", "0.99", "6.5e-1"];
        string[] texts =
        [
            "The bull case answers the stretch.", "  padded  ", " ", "Quotes \" and \\ and <b> & é ✓ 🚀 and a\nnew line\tand \u0001",
            new string('x', 1999), new string('y', 2000), new string('z', 2001), new string('w', 4000), new string('v', 1998) + "🚀x",
        ];
        for (var i = 0; i < 600; i++)
        {
            var proposal = new StringBuilder("{ ");
            proposal.Append(CultureInfo.InvariantCulture, $"\"action\": \"{Pick(random, "buy", "short", "hold", "avoid")}\", ");
            proposal.Append(CultureInfo.InvariantCulture, $"\"sizePct\": {Pick(random, sizes)}, ");
            if (random.Next(3) != 0)
            {
                proposal.Append(CultureInfo.InvariantCulture, $"\"stopPct\": {Pick(random, stops)}, ");
            }

            proposal.Append(CultureInfo.InvariantCulture, $"\"horizonDays\": {Pick(random, horizons)}, \"upProbability\": {Pick(random, probabilities)}, \"conviction\": 4, ");
            proposal.Append(CultureInfo.InvariantCulture, $"\"thesis\": {JsonSerializer.Serialize(Pick(random, texts))}, \"invalidation\": \"i\", ");
            proposal.Append(CultureInfo.InvariantCulture, $"\"rationale\": {JsonSerializer.Serialize(Pick(random, texts))} }}");
            var asset = S.Asset(Pick(random, "NVDA", " nvda ", "BRK.B"));
            var snapshot = PriceSnapshotRules.SnapshotJson(asset, S.History.Skip(random.Next(0, S.History.Count + 1)), S.Start);
            var request = Pick(random, S.Request(), S.Request(" brk.b "), """{ "symbol": "" }""", """{ "sector": "tech" }""", """{ "symbol": " ", "notes": "n" }""");
            var runId = Guid.CreateVersion7();

            Assert.Equal(Oracle090.Record(proposal.ToString(), snapshot, request, runId), Rule(proposal.ToString(), snapshot, request, runId));
        }
    }

    [Fact]
    public void FR518_record_fails_with_the_0_9_0_messages_in_its_order()
    {
        var runId = Guid.CreateVersion7();
        var noBars = PriceSnapshotRules.SnapshotJson(S.Asset(), [], S.Start);
        (string? Proposal, string? Snapshot, string? Request)[] cases =
        [
            (null, S.Snapshot(), S.Request()), (S.Proposal, null, S.Request()), (S.Proposal, S.Snapshot(), null), (null, null, null),
            (S.Proposal.Replace("\"buy\"", "\"sell\"", StringComparison.Ordinal), S.Snapshot(), S.Request()),
            (S.Proposal.Replace("\"buy\"", "7", StringComparison.Ordinal), noBars, S.Request()),
            (S.Proposal, noBars, S.Request()),
            (S.Proposal, S.Snapshot().Replace("\"asOf\":\"2030-12-02\"", "\"asOf\":null", StringComparison.Ordinal), S.Request()),
            (S.Proposal, S.Snapshot().Replace("\"asOf\":\"2030-12-02\"", "\"asOf\":\"2030-12-02T00:00:00Z\"", StringComparison.Ordinal), S.Request()),
        ];

        foreach (var (proposal, snapshot, request) in cases)
        {
            Assert.Equal(Oracle090.Record(proposal, snapshot, request, runId), Rule(proposal, snapshot, request, runId));
        }
    }

    /// <summary>Why <c>markets.risk-limits</c> and <c>markets.case-grounding</c> stay compiled: a reply that isn't JSON is
    /// reported with the JSON parser's own message, which no formula can write.</summary>
    [Fact]
    public async Task FR518_risk_limits_and_case_grounding_stay_compiled_because_a_reply_that_isnt_json_quotes_the_parser()
    {
        var risk = await new RiskLimitsGuard(new FakeInputs(Contexts.Run())).EvaluateAsync(
            Contexts.Guard("propose", new StageOutputFact(MarketsArtifacts.Proposal, ArtifactFormat.Json, "I propose to buy 4%.")), Ct);
        var scan = await new CaseGroundingGuard(new FakeInputs(Contexts.Run())).EvaluateAsync(
            Contexts.Guard("scan", new StageOutputFact(MarketsArtifacts.Scan, ArtifactFormat.Json, "{ \"points\": [ }")), Ct);

        Assert.StartsWith("markets.risk-limits: proposal is not valid JSON: 'I' is an invalid start of a value.", Assert.Single(risk.Reasons), StringComparison.Ordinal);
        Assert.StartsWith("markets.case-grounding: scan is not valid JSON: ", Assert.Single(scan.Reasons), StringComparison.Ordinal);
        Assert.Contains("LineNumber: 0", Assert.Single(scan.Reasons), StringComparison.Ordinal);
    }

    /// <summary>Why <c>markets.case-grounding</c> stays compiled (also): its findings come point by point, so a C2 on one
    /// point comes before a C1 on the next; one check per kind would group them by kind, and only <c>numbers_grounded</c>
    /// quotes a number as written (<c>"1,200"</c>).</summary>
    [Fact]
    public void FR518_case_grounding_findings_come_point_by_point_with_numbers_as_written()
    {
        var findings = CaseGroundingRules.Check(
            [new GroundedPoint("Revenue of 1,200 units", ["price:lastClose"]), new GroundedPoint("Stretched", ["chart:1"]), new GroundedPoint("Up 9%", [])],
            GroundedKind.Scan, PriceSnapshot.Read(S.Snapshot()), ResearchRequest.Read(S.Request()));

        Assert.Equal(
            ["C2: points[0] states \"1,200\", which isn't in its refs", "C1: points[1] cites \"chart:1\", which isn't a price:, news: or case: ref", "C3: points[2] has no refs"],
            findings);
    }

    /// <summary>The rule's artefact, or its failure message.</summary>
    private static string Rule(string? proposal, string? snapshot, string? request, Guid runId)
    {
        var result = MarketsRuleHarness.RecordResult(proposal, snapshot, request, runId);
        return result.State == ComputeState.Completed ? result.Output! : result.Message!;
    }

    /// <summary>The 0.9.0 markets code the rules replaced, the oracle.</summary>
    private static class Oracle090
    {
        public static List<string> Universe(string snapshotJson, string? profileJson)
        {
            var snapshot = PriceSnapshot.Read(snapshotJson);
            var profile = profileJson is null ? DeskProfile.Default : DeskProfile.Read(profileJson);
            var findings = new List<string>();
            var symbol = snapshot.Symbol;
            if (!snapshot.Tradable)
            {
                findings.Add($"U1: {symbol} isn't tradable");
            }
            else if (!string.Equals(snapshot.Class, MarketAsset.UsEquity, StringComparison.Ordinal))
            {
                findings.Add($"U1: {symbol} is {(snapshot.Class.Length == 0 ? "an unknown class" : snapshot.Class)}, not a US equity or ETF");
            }

            if (profile.Restricted.Contains(symbol.ToUpperInvariant(), StringComparer.Ordinal))
            {
                findings.Add($"U2: {symbol} is on the desk's restricted list");
            }

            if (snapshot.BarCount < 20)
            {
                findings.Add($"U3: {symbol} has {snapshot.BarCount.ToString(CultureInfo.InvariantCulture)} daily bars; at least 20 are needed");
            }

            return findings;
        }

        /// <summary><c>markets.record</c>'s artefact, or its failure message.</summary>
        public static string Record(string? proposalJson, string? snapshotJson, string? requestJson, Guid runId)
        {
            if (proposalJson is null || snapshotJson is null || requestJson is null)
            {
                return "markets.record: the run has no proposal, price_snapshot or research_request.";
            }

            try
            {
                return DecisionRecordJson(Proposal.Read(proposalJson), PriceSnapshot.Read(snapshotJson), ResearchRequest.Read(requestJson), runId);
            }
            catch (FormatException e)
            {
                return "markets.record: " + e.Message;
            }
        }

        private static string DecisionRecordJson(Proposal proposal, PriceSnapshot snapshot, ResearchRequest request, Guid runId)
        {
            var close = snapshot.LastClose ?? throw new FormatException("price_snapshot has no lastClose.");
            var date = snapshot.AsOf ?? throw new FormatException("price_snapshot has no asOf.");
            var summary = proposal.Rationale.Trim() is { Length: > 0 } rationale ? rationale : proposal.Thesis.Trim();
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WriteString("action", Proposal.Wire(proposal.Action));
                w.WriteString("symbol", request.Symbol.Length > 0 ? request.Symbol : snapshot.Symbol);
                w.WriteNumber("entryClose", close);
                w.WriteString("entryDate", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                w.WriteNumber("sizePct", proposal.SizePct);
                if (proposal.StopPct is { } stop)
                {
                    w.WriteNumber("stopPct", stop);
                }

                w.WriteNumber("horizonDays", proposal.HorizonDays);
                w.WriteNumber("upProbability", proposal.UpProbability);
                w.WriteString("summary", summary.Length > 2000 ? summary[..1999] + "…" : summary);
                w.WriteString("runId", runId.ToString("D"));
                w.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }
}

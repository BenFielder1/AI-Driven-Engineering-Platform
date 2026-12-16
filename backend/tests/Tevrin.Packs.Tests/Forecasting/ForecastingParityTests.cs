using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule beyond the tests' own inputs): the converted rules give what the 0.9.0 code gave on
/// many generated inputs a real run can produce, edge cases included (rounding midpoints, a spread of exactly 0.25, an
/// end exactly 24 hours after a start with a fraction of a second, labels out of order). <see cref="Oracle090"/> is the
/// 0.9.0 code, kept here as the oracle only.
/// </summary>
public class ForecastingParityTests
{
    private static readonly string[] Labels = [.. ForecastingAgents.Forecasters, "forecaster-extra"];

    private static decimal Probability(Random random) => random.Next(4) switch
    {
        0 => new decimal(random.Next(1, 100), 0, 0, false, 2),
        1 => new decimal(random.Next(10, 991), 0, 0, false, 3),
        2 => new decimal(random.Next(100, 9901), 0, 0, false, 4),
        _ => new decimal(random.Next(1, 10) * 10, 0, 0, false, 3), // written with a trailing zero (0.300)
    };

    /// <summary>Probabilities as a forecaster might write them: 13–28 places, exponent forms, midpoints at 3 and 12 places,
    /// and the 12-place carry.</summary>
    private static readonly string[] EdgeProbabilities =
    [
        "0.1234567890123", "0.1234567890123456789012345678", "0.98765432109876543210987654", "0.12345678901234567",
        "6.5e-1", "1e-2", "2.5E-1", "0.2225", "0.0005", "0.6665", "0.1234567890125", "0.9999999999995", "0.0000000000005",
        "0.2500000000005", "0.01", "0.99", "0.300", "0.5",
    ];

    /// <summary>Yes prices at the edges and stance midpoints.</summary>
    private static readonly decimal[] EdgePrices = [0m, 1m, 0.445m, 0.455m, 0.5m, 0.4805m];

    private static string Raw(string probability) =>
        $$"""{ "probability": {{probability}}, "confidence": "medium", "reasoning": "r", "keyFactors": [ "k" ] }""";

    private static AggregateListFact EdgeList(Random random, int count) =>
        new([.. Labels.OrderBy(_ => random.Next()).Take(count).Select(l => new AggregateItem(l, Raw(EdgeProbabilities[random.Next(EdgeProbabilities.Length)])))]);

    private static AggregateListFact List(Random random, int count)
    {
        var labels = Labels.OrderBy(_ => random.Next()).Take(count).ToList();
        return new([.. labels.Select(l => new AggregateItem(l, S.Forecast(Probability(random), random.Next(2) == 0 ? "low" : "high")))]);
    }

    [Fact]
    public void FR518_combine_writes_the_0_9_0_consensus_byte_for_byte()
    {
        var random = new Random(518);
        for (var i = 0; i < 400; i++)
        {
            var list = List(random, random.Next(1, 5));
            var yes = Probability(random);

            Assert.Equal(Oracle090.Combine(list, yes), ForecastingRuleHarness.Combine(list, yes).ToJson());
        }

        for (var i = 0; i < 600; i++)
        {
            var list = EdgeList(random, random.Next(1, 5));
            var yes = EdgePrices[random.Next(EdgePrices.Length)];

            Assert.Equal(Oracle090.Combine(list, yes), ForecastingRuleHarness.Combine(list, yes).ToJson());
        }

        // Midpoints round half up, an edge of exactly ±0.05 and a mean that is a repeating decimal.
        foreach (var (p, yes) in new[] { (new[] { 0.3335m, 0.3335m, 0.3335m }, 0.5m), ([0.1m, 0.2m, 0.2m], 0.117m), ([0.55m, 0.55m, 0.55m], 0.5m), ([0.45m, 0.45m, 0.45m], 0.5m), ([0.0005m, 0.0005m, 0.0005m], 0.001m) })
        {
            var list = new AggregateListFact([.. ForecastingAgents.Forecasters.Zip(p, (a, v) => new AggregateItem(a, S.Forecast(v)))]);
            Assert.Equal(Oracle090.Combine(list, yes), ForecastingRuleHarness.Combine(list, yes).ToJson());
        }
    }

    [Fact]
    public void FR518_spread_warns_with_the_0_9_0_text()
    {
        var random = new Random(414);
        for (var i = 0; i < 400; i++)
        {
            var list = List(random, random.Next(1, 5));

            Assert.Equal(Oracle090.SpreadWarning(list), ForecastingRuleHarness.SpreadWarning(list));
        }

        for (var i = 0; i < 600; i++)
        {
            var list = EdgeList(random, random.Next(1, 5));

            Assert.Equal(Oracle090.SpreadWarning(list), ForecastingRuleHarness.SpreadWarning(list));
        }

        foreach (var pair in new[] { new[] { "0.1234567890125", "0.9999999999995" }, ["0.0000000000005", "0.2500000000005"], ["1e-2", "6.5e-1"], ["0.1234567890123456789012345678", "0.98765432109876543210987654"] })
        {
            var list = new AggregateListFact([.. pair.Select((v, i) => new AggregateItem(Labels[i], Raw(v)))]);
            Assert.Equal(Oracle090.SpreadWarning(list), ForecastingRuleHarness.SpreadWarning(list));
        }

        foreach (var p in new[] { new[] { 0.40m, 0.65m }, [0.4m, 0.65m], [0.1m, 0.35m], [0.100m, 0.349m], [0.01m, 0.99m], [0.2555m, 0.0005m] })
        {
            var list = new AggregateListFact([.. p.Select((v, i) => new AggregateItem(Labels[i], S.Forecast(v)))]);
            Assert.Equal(Oracle090.SpreadWarning(list), ForecastingRuleHarness.SpreadWarning(list));
        }
    }

    [Fact]
    public void FR518_market_open_finds_what_0_9_0_found()
    {
        var random = new Random(411);
        var start = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        string[][] outcomes = [["Yes", "No"], ["No", "Yes"], ["Up", "Down"], ["Yes"], [], ["Yes", "No", "Maybe"]];
        for (var i = 0; i < 600; i++)
        {
            var started = start.AddTicks(random.Next(3) == 0 ? random.Next(0, 10_000_000) : 0);
            var end = random.Next(5) == 0 ? (DateTimeOffset?)null : start.AddHours(24).AddSeconds(random.Next(-4, 5) * (random.Next(2) == 0 ? 1 : 3600));
            var market = S.Market(random.Next(2) == 0, null, outcomes[random.Next(outcomes.Length)]) with { EndDate = end };
            if (random.Next(4) == 0)
            {
                market = market with { EventSlug = S.EventSlug, EventMarkets = random.Next(0, 4) };
            }

            var json = MarketSnapshotRules.MarketJson(market);
            Assert.Equal(Oracle090.Open(json, started), ForecastingRuleHarness.MarketOpen(json, started));
        }

        // A start with a fraction of a second against a whole-second end at about +24 h.
        foreach (var ticks in new[] { 1L, 4_999_999L, 5_000_000L, 9_999_999L })
        {
            var started = start.AddTicks(ticks);
            foreach (var seconds in new[] { -1, 0, 1, 2 })
            {
                var json = MarketSnapshotRules.MarketJson(S.Market() with { EndDate = start.AddHours(24).AddSeconds(seconds) });
                Assert.Equal(Oracle090.Open(json, started), ForecastingRuleHarness.MarketOpen(json, started));
            }
        }
    }

    /// <summary>The 0.9.0 forecasting code the rules replaced (<c>Combine.cs</c>, <c>MarketSnapshotRules.Open</c>), the oracle.</summary>
    private static class Oracle090
    {
        private static decimal Round(decimal value, int places) =>
            decimal.Round(value, places, MidpointRounding.AwayFromZero) + new decimal(0, 0, 0, false, (byte)places);

        /// <summary>0.9.0's writer: one compact JSON object with readable text.</summary>
        private static string Write(Action<Utf8JsonWriter> body)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                writer.WriteStartObject();
                body(writer);
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static string Display(decimal value) => value.ToString("0.00##########", CultureInfo.InvariantCulture);

        private static List<(string Agent, decimal Probability, string Confidence)> Read(AggregateListFact list) =>
            [.. list.Items.Select(i =>
            {
                using var document = JsonDocument.Parse(i.Content);
                var root = document.RootElement;
                return (i.Label, root.GetProperty("probability").GetDecimal(), root.GetProperty("confidence").GetString() ?? string.Empty);
            })];

        private static int Rank(string agent) =>
            ForecastingAgents.Forecasters.ToList().IndexOf(agent) is var i and >= 0 ? i : ForecastingAgents.Forecasters.Count;

        public static string Combine(AggregateListFact list, decimal yes)
        {
            var ordered = Read(list).Select((b, i) => (b, i)).OrderBy(x => Rank(x.b.Agent)).ThenBy(x => x.i).Select(x => x.b).ToList();
            var ps = ordered.Select(b => b.Probability).ToList();
            var probability = Round(ps.Sum() / ps.Count, 3);
            var spread = Round(ps.Max() - ps.Min(), 3);
            var edge = Round(probability - yes, 3);
            var stance = edge >= 0.05m ? "above_market" : edge <= -0.05m ? "below_market" : "in_line";
            return Write(w =>
            {
                w.WriteNumber("probability", probability);
                w.WriteNumber("spread", spread);
                w.WriteNumber("edge", edge);
                w.WriteString("stance", stance);
                w.WriteBoolean("disagreement", spread >= 0.25m);
                w.WriteStartArray("branches");
                foreach (var (agent, p, confidence) in ordered)
                {
                    w.WriteStartObject();
                    w.WriteString("agent", agent);
                    w.WriteNumber("probability", p);
                    w.WriteString("confidence", confidence);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
            });
        }

        public static string? SpreadWarning(AggregateListFact list)
        {
            var branches = Read(list);
            var (min, max) = (branches.Min(b => b.Probability), branches.Max(b => b.Probability));
            var spread = Round(max - min, 3);
            return spread >= 0.25m ? $"S1: forecasters disagree by {Display(spread)} ({Display(min)}–{Display(max)})" : null;
        }

        public static List<string> Open(string json, DateTimeOffset runStart)
        {
            var market = MarketSnapshot.Read(json);
            var findings = new List<string>();
            if (market.Closed)
            {
                findings.Add($"O1: market {market.Slug} is closed");
            }

            if (market.EventMarkets is > 1 and var count)
            {
                findings.Add($"O2: event {market.EventSlug ?? market.Slug} has {count.ToString(CultureInfo.InvariantCulture)} markets; give a market slug");
            }
            else if (!market.Outcomes.SequenceEqual(["Yes", "No"], StringComparer.Ordinal))
            {
                findings.Add($"O2: market {market.Slug} has outcomes [{string.Join(", ", market.Outcomes)}], not [Yes, No]");
            }

            if (market.EndDate is { } end && end - runStart <= TimeSpan.FromHours(24))
            {
                findings.Add($"O3: market {market.Slug} ends {ForecastingNumbers.Timestamp(end)}, within 24 hours of the run's start");
            }

            return findings;
        }
    }
}

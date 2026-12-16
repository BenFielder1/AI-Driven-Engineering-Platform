using System.Text.Json.Nodes;
using Tevrin.Packs.Careers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-515, FR-518 (1.0.0 M98): 0.9.0's careers fit score (<c>FitRules.Score</c> and <c>FitResult.ToJson</c>), kept here as
/// the oracle only: the pack runs the <c>fit-score</c> rule, and the FR-515 parity test compares its bytes with these.
/// §4.79, D-0.9.0-6: <c>must</c> weighs 3 and <c>nice</c> 1; <c>met</c> counts 1, <c>partial</c> 0.5 and <c>missing</c>
/// (or no match) 0; <c>score = round_half_up(100 × Σ(weight × match) / Σ weight)</c>. Bands: ≥ 75 strong, 60–74 good,
/// 40–59 weak, &lt; 40 poor; a missing <c>must</c> caps the band at weak.
/// </summary>
internal static class FitScoreOracle090
{
    private const int MustWeight = 3;

    private const int NiceWeight = 1;

    /// <summary>The <c>fit</c> artifact 0.9.0 wrote for <paramref name="job"/> and <paramref name="assessment"/>.</summary>
    public static string Fit(Job job, FitAssessment assessment)
    {
        decimal total = 0;
        decimal weights = 0;
        int met = 0, partial = 0, missing = 0;
        var mustMissing = new List<string>();
        foreach (var requirement in job.Requirements)
        {
            var weight = requirement.Must ? MustWeight : NiceWeight;
            var level = assessment.Matches.FirstOrDefault(m => string.Equals(m.RequirementId, requirement.Id, StringComparison.Ordinal))?.Level
                ?? MatchLevel.Missing;
            weights += weight;
            switch (level)
            {
                case MatchLevel.Met:
                    met++;
                    total += weight;
                    break;
                case MatchLevel.Partial:
                    partial++;
                    total += weight * 0.5m;
                    break;
                default:
                    missing++;
                    if (requirement.Must)
                    {
                        mustMissing.Add(requirement.Id);
                    }

                    break;
            }
        }

        var score = weights == 0 ? 0 : (int)Math.Round(100 * total / weights, 0, MidpointRounding.AwayFromZero);
        var band = Band(score);
        if (mustMissing.Count > 0 && band is "strong" or "good")
        {
            band = "weak";
        }

        return CareersJson.Write(new JsonObject
        {
            ["score"] = score,
            ["band"] = band,
            ["counts"] = new JsonObject { ["met"] = met, ["partial"] = partial, ["missing"] = missing },
            ["mustMissing"] = new JsonArray([.. mustMissing.Select(id => (JsonNode)JsonValue.Create(id))]),
            ["dealBreakersHit"] = new JsonArray([.. assessment.DealBreakersHit.Select(d => (JsonNode)new JsonObject { ["rule"] = d.Rule, ["reason"] = d.Reason })]),
        });
    }

    private static string Band(int score) => score switch
    {
        >= 75 => "strong",
        >= 60 => "good",
        >= 40 => "weak",
        _ => "poor",
    };
}

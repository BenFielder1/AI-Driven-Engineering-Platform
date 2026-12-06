using System.Text.Json.Nodes;

namespace Tevrin.Pack.Careers;

/// <summary>§4.79: the fit bands.</summary>
public static class FitBands
{
    public const string Strong = "strong";

    public const string Good = "good";

    public const string Weak = "weak";

    public const string Poor = "poor";
}

/// <summary>§4.79: the computed <c>fit</c>.</summary>
public sealed record FitResult(
    int Score, string Band, int Met, int Partial, int Missing, IReadOnlyList<string> MustMissing, IReadOnlyList<DealBreakerHit> DealBreakersHit)
{
    /// <summary>The <c>fit</c> artifact (§5.1).</summary>
    public string ToJson() => CareersJson.Write(new JsonObject
    {
        ["score"] = Score,
        ["band"] = Band,
        ["counts"] = new JsonObject { ["met"] = Met, ["partial"] = Partial, ["missing"] = Missing },
        ["mustMissing"] = new JsonArray([.. MustMissing.Select(id => (JsonNode)JsonValue.Create(id))]),
        ["dealBreakersHit"] = new JsonArray([.. DealBreakersHit.Select(d => (JsonNode)new JsonObject { ["rule"] = d.Rule, ["reason"] = d.Reason })]),
    });

    /// <summary>Reads a stored <c>fit</c> (score, band and deal breakers).</summary>
    public static FitResult Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.Fit);
        var root = document.RootElement;
        var counts = CareersJson.Obj(root, "counts");
        return new FitResult(
            (int)(CareersJson.Num(root, "score") ?? 0),
            CareersJson.Str(root, "band") ?? string.Empty,
            (int)(CareersJson.Num(counts, "met") ?? 0),
            (int)(CareersJson.Num(counts, "partial") ?? 0),
            (int)(CareersJson.Num(counts, "missing") ?? 0),
            CareersJson.Strings(root, "mustMissing"),
            FitAssessment.ReadDealBreakers(root));
    }
}

/// <summary>
/// FR-383, §4.79, D-0.9.0-6: the fit score, pure: <c>must</c> weighs 3 and <c>nice</c> 1; <c>met</c> counts 1,
/// <c>partial</c> 0.5 and <c>missing</c> (or no match) 0; <c>score = round_half_up(100 × Σ(weight × match) / Σ weight)</c>.
/// Bands: ≥ 75 strong, 60–74 good, 40–59 weak, &lt; 40 poor; a missing <c>must</c> caps the band at weak. FR-518 (1.0.0):
/// the pack runs the <c>fit-score</c> rule (<c>Rules/fit-score.rule.yaml</c>) instead; this stays as the reference the
/// engine's FR-515 parity test compares the computation's bytes with (removed in the 1.0.0 clean-up, M98). The evidence and
/// threshold checks are the <c>fit-evidence</c> and <c>fit-threshold</c> rules.
/// </summary>
public static class FitRules
{
    public const int MustWeight = 3;

    public const int NiceWeight = 1;

    public static FitResult Score(Job job, FitAssessment assessment)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(assessment);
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
        if (mustMissing.Count > 0 && band is FitBands.Strong or FitBands.Good)
        {
            band = FitBands.Weak;
        }

        return new FitResult(score, band, met, partial, missing, mustMissing, assessment.DealBreakersHit);
    }

    /// <summary>§4.79: the band of a score, before the missing-must cap.</summary>
    public static string Band(int score) => score switch
    {
        >= 75 => FitBands.Strong,
        >= 60 => FitBands.Good,
        >= 40 => FitBands.Weak,
        _ => FitBands.Poor,
    };
}

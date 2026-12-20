using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-515, FR-518 (1.0.0 M98): 0.9.0's careers fit score (<c>FitRules.Score</c> and <c>FitResult.ToJson</c>), kept here as
/// the oracle only: the pack runs the <c>fit-score</c> rule, and the FR-515 parity test compares its bytes with these.
/// §4.79, D-0.9.0-6: <c>must</c> weighs 3 and <c>nice</c> 1; <c>met</c> counts 1, <c>partial</c> 0.5 and <c>missing</c>
/// (or no match) 0; <c>score = round_half_up(100 × Σ(weight × match) / Σ weight)</c>. Bands: ≥ 75 strong, 60–74 good,
/// 40–59 weak, &lt; 40 poor; a missing <c>must</c> caps the band at weak. FR-621 (1.1.0): it reads the job and the
/// assessment itself (0.9.0's readers: a blank or non-string field is absent), and writes as 0.9.0's <c>CareersJson.Write</c>.
/// </summary>
internal static class FitScoreOracle090
{
    private const int MustWeight = 3;

    private const int NiceWeight = 1;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The <c>fit</c> artifact 0.9.0 wrote for the <paramref name="jobJson"/> and <paramref name="assessmentJson"/>.</summary>
    public static string Fit(string jobJson, string assessmentJson)
    {
        using var jobDocument = JsonDocument.Parse(jobJson);
        using var assessmentDocument = JsonDocument.Parse(assessmentJson);
        var requirements = Arr(jobDocument.RootElement, "requirements").Select(r => (Id: Str(r, "id") ?? string.Empty, Must: Str(r, "kind") == "must")).ToList();
        var matches = Arr(assessmentDocument.RootElement, "matches").Select(m => (Id: Str(m, "requirementId") ?? string.Empty, Level: Str(m, "match"))).ToList();
        var dealBreakers = Arr(assessmentDocument.RootElement, "dealBreakersHit").Select(d => (Rule: Str(d, "rule") ?? string.Empty, Reason: Str(d, "reason") ?? string.Empty)).ToList();
        decimal total = 0;
        decimal weights = 0;
        int met = 0, partial = 0, missing = 0;
        var mustMissing = new List<string>();
        foreach (var requirement in requirements)
        {
            var weight = requirement.Must ? MustWeight : NiceWeight;
            var level = matches.Where(m => string.Equals(m.Id, requirement.Id, StringComparison.Ordinal)).Select(m => m.Level).FirstOrDefault();
            weights += weight;
            switch (level)
            {
                case "met":
                    met++;
                    total += weight;
                    break;
                case "partial":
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

        return new JsonObject
        {
            ["score"] = score,
            ["band"] = band,
            ["counts"] = new JsonObject { ["met"] = met, ["partial"] = partial, ["missing"] = missing },
            ["mustMissing"] = new JsonArray([.. mustMissing.Select(id => (JsonNode)JsonValue.Create(id))]),
            ["dealBreakersHit"] = new JsonArray([.. dealBreakers.Select(d => (JsonNode)new JsonObject { ["rule"] = d.Rule, ["reason"] = d.Reason })]),
        }.ToJsonString(WriteOptions);
    }

    private static List<JsonElement> Arr(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToList()
            : [];

    private static string? Str(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    private static string Band(int score) => score switch
    {
        >= 75 => "strong",
        >= 60 => "good",
        >= 40 => "weak",
        _ => "poor",
    };
}

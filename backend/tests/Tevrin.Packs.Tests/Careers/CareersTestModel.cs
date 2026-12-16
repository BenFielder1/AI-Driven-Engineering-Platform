using System.Text.Json.Nodes;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>
/// FR-518 (1.0.0 M98): what only the tests still use after the fit score, threshold and tracker became rules, moved here
/// from the pack unchanged so the tests' assertions stay as they were: the fit bands, <c>search_profile</c>'s reader and
/// <c>fit</c>'s writer (the rules write <c>fit</c> and read <c>search_profile</c> in the pack).
/// </summary>
internal static class FitBands
{
    public const string Strong = "strong";

    public const string Good = "good";

    public const string Weak = "weak";

    public const string Poor = "poor";
}

/// <summary>§5.1: <c>search_profile</c>, the fields the <c>fit-threshold</c> rule reads (<c>minFitScore</c>, default 60).</summary>
internal sealed record SearchProfile(decimal MinFitScore)
{
    public const decimal DefaultMinFitScore = 60;

    public static SearchProfile Default { get; } = new(DefaultMinFitScore);

    public static SearchProfile Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.SearchProfile);
        return new SearchProfile(CareersJson.Num(document.RootElement, "minFitScore") ?? DefaultMinFitScore);
    }
}

/// <summary>The <c>fit</c> artifact (§5.1) of a <see cref="FitResult"/>, as 0.9.0's <c>FitResult.ToJson</c> wrote it.</summary>
internal static class FitResultJson
{
    public static string ToJson(this FitResult fit)
    {
        ArgumentNullException.ThrowIfNull(fit);
        return CareersJson.Write(new JsonObject
        {
            ["score"] = fit.Score,
            ["band"] = fit.Band,
            ["counts"] = new JsonObject { ["met"] = fit.Met, ["partial"] = fit.Partial, ["missing"] = fit.Missing },
            ["mustMissing"] = new JsonArray([.. fit.MustMissing.Select(id => (JsonNode)JsonValue.Create(id))]),
            ["dealBreakersHit"] = new JsonArray([.. fit.DealBreakersHit.Select(d => (JsonNode)new JsonObject { ["rule"] = d.Rule, ["reason"] = d.Reason })]),
        });
    }
}

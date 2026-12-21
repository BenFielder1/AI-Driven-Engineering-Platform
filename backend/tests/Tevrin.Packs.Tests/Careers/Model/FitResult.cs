namespace Tevrin.Packs.Careers;

/// <summary>§4.79: the computed <c>fit</c>.</summary>
public sealed record FitResult(
    int Score, string Band, int Met, int Partial, int Missing, IReadOnlyList<string> MustMissing, IReadOnlyList<DealBreakerHit> DealBreakersHit)
{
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

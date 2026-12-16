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

/// <summary>
/// FR-383, §4.79: <see cref="Evidence"/> (<c>careers.fit-evidence</c>): E1 every requirement id appears exactly once and no
/// match names an id that isn't a requirement; E2 every <c>met</c>/<c>partial</c> has evidence; E3 every evidence id is in
/// the master CV. It stays compiled (D-1.0.0-58: its unparsable-output finding quotes the parser). FR-518 (1.0.0): the fit
/// score and the threshold check are the <c>fit-score</c> and <c>fit-threshold</c> rules (<c>Rules/</c>).
/// </summary>
public static class FitRules
{
    public static IReadOnlyList<string> Evidence(Job job, FitAssessment assessment, MasterCv masterCv)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentNullException.ThrowIfNull(masterCv);
        var e1 = new List<string>();
        var e2 = new List<string>();
        var e3 = new List<string>();
        var requirementIds = job.Requirements.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var requirement in job.Requirements)
        {
            var count = assessment.Matches.Count(m => string.Equals(m.RequirementId, requirement.Id, StringComparison.Ordinal));
            if (count == 0)
            {
                e1.Add($"E1: requirement {requirement.Id} has no match");
            }
            else if (count > 1)
            {
                e1.Add($"E1: requirement {requirement.Id} is matched {count} times");
            }
        }

        for (var i = 0; i < assessment.Matches.Count; i++)
        {
            var match = assessment.Matches[i];
            if (!requirementIds.Contains(match.RequirementId))
            {
                e1.Add($"E1: matches[{i}] names requirement \"{match.RequirementId}\", which isn't a requirement of the job");
            }

            if (match.Level is MatchLevel.Met or MatchLevel.Partial && match.Evidence.Count == 0)
            {
                e2.Add($"E2: matches[{i}] ({match.RequirementId}) is {LevelName(match.Level)} but has no evidence");
            }

            for (var j = 0; j < match.Evidence.Count; j++)
            {
                if (masterCv.Item(match.Evidence[j]) is null)
                {
                    e3.Add($"E3: matches[{i}].evidence[{j}] \"{match.Evidence[j]}\" isn't in the master CV");
                }
            }
        }

        return [.. e1, .. e2, .. e3];
    }

    private static string LevelName(MatchLevel? level) => level == MatchLevel.Met ? "met" : "partial";
}

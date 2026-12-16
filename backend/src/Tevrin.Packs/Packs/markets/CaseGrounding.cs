using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Markets;

/// <summary>§4.98: what a grounded output is, which decides whether <c>case:&lt;n&gt;</c> refs are allowed.</summary>
public enum GroundedKind
{
    Scan = 0,
    Case = 1,

    /// <summary>A rebuttal: it may cite <c>case:&lt;n&gt;</c>, the n-th point (from 1) of the other side's case.</summary>
    Rebuttal = 2,
}

/// <summary>
/// FR-423, §4.98: the pure grounding rules on the <c>points</c> of <c>scan</c>, the cases and the rebuttals. Findings come
/// point by point:
/// <list type="bullet">
/// <item>C3: the point has no refs (its numbers aren't checked then);</item>
/// <item>C1: every ref exists: <c>price:&lt;field&gt;</c> a numeric <c>price_snapshot</c> field with a value,
/// <c>news:&lt;id&gt;</c> a <c>research_request.news</c> item, <c>case:&lt;n&gt;</c> (rebuttals only) a point of the other
/// side's case;</item>
/// <item>C2: every number in the text, window lengths aside, is among its refs' numbers: a field's stored value (or its
/// size, since text drops the sign: "fell 2.8%"), the news item's text, the cited case point's text.</item>
/// </list>
/// </summary>
public static class CaseGroundingRules
{
    public static IReadOnlyList<string> Check(
        IReadOnlyList<GroundedPoint> points,
        GroundedKind kind,
        PriceSnapshot snapshot,
        ResearchRequest request,
        IReadOnlyList<GroundedPoint>? otherCase = null,
        string otherSide = "other")
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(request);
        var news = request.News.GroupBy(n => n.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Text, StringComparer.Ordinal);
        var findings = new List<string>();
        for (var i = 0; i < points.Count; i++)
        {
            var name = $"points[{Count(i)}]";
            var point = points[i];
            if (point.Refs.Count == 0)
            {
                findings.Add($"C3: {name} has no refs");
                continue;
            }

            var allowed = new HashSet<decimal>();
            foreach (var reference in point.Refs)
            {
                if (Resolve(reference, kind, snapshot, news, otherCase, otherSide, allowed) is { } problem)
                {
                    findings.Add($"C1: {name} cites \"{reference}\", {problem}");
                }
            }

            foreach (var number in MarketsText.Unsupported(MarketsText.NumbersOutsideWindows(point.Text), allowed))
            {
                findings.Add($"C2: {name} states \"{number.Raw}\", which isn't in its refs");
            }
        }

        return findings;
    }

    /// <summary>Adds <paramref name="reference"/>'s numbers to <paramref name="allowed"/>, or says why it doesn't exist.</summary>
    private static string? Resolve(
        string reference,
        GroundedKind kind,
        PriceSnapshot snapshot,
        Dictionary<string, string> news,
        IReadOnlyList<GroundedPoint>? otherCase,
        string otherSide,
        HashSet<decimal> allowed)
    {
        var colon = reference.IndexOf(':', StringComparison.Ordinal);
        var (prefix, target) = colon < 0 ? (reference, string.Empty) : (reference[..colon], reference[(colon + 1)..]);
        switch (prefix)
        {
            case "price":
                if (snapshot.Field(target) is not { } value)
                {
                    return "which isn't a numeric price_snapshot field";
                }

                allowed.Add(value);
                allowed.Add(Math.Abs(value));
                return null;

            case "news":
                if (!news.TryGetValue(target, out var text))
                {
                    return "which isn't a news item in the request";
                }

                allowed.UnionWith(MarketsText.Numbers(text).Select(n => n.Value));
                return null;

            case "case" when kind != GroundedKind.Rebuttal:
                return "but only a rebuttal may cite the other side's case";

            case "case":
                var count = otherCase?.Count ?? 0;
                if (!int.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > count)
                {
                    return $"but the {otherSide} case has {Count(count)} points";
                }

                allowed.UnionWith(MarketsText.Numbers(otherCase![n - 1].Text).Select(x => x.Value));
                return null;

            default:
                return "which isn't a price:, news: or case: ref";
        }
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// FR-423: <c>markets.case-grounding</c>, the engine adapter of <see cref="CaseGroundingRules"/> on <c>scan</c>, the cases
/// and the rebuttals (the stage output it validates names which). It reads the run's <c>price_snapshot</c> and
/// <c>research_request</c>, and for a rebuttal the other side's case, failing with one reason per finding (fed back to the
/// next attempt).
/// </summary>
public sealed class CaseGroundingGuard(IMarketsInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("markets.case-grounding: there is no output to check.");
        }

        if (KindOf(output.ArtifactKey) is not { } target)
        {
            return GuardResult.Fail($"markets.case-grounding: {output.ArtifactKey} isn't a scan, case or rebuttal.");
        }

        var (kind, other, side) = target;
        var snapshot = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.PriceSnapshot, cancellationToken).ConfigureAwait(false);
        var request = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.ResearchRequest, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || request is null)
        {
            return GuardResult.Fail("markets.case-grounding: the run has no price_snapshot or research_request.");
        }

        try
        {
            IReadOnlyList<GroundedPoint>? otherCase = null;
            if (other is not null && await inputs.ReadArtifactAsync(context.RunId, other, cancellationToken).ConfigureAwait(false) is { } json)
            {
                otherCase = GroundedPoint.ReadPoints(json, other);
            }

            var findings = CaseGroundingRules.Check(
                GroundedPoint.ReadPoints(output.Content, output.ArtifactKey), kind, PriceSnapshot.Read(snapshot), ResearchRequest.Read(request), otherCase, side);
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("markets.case-grounding: " + e.Message);
        }
    }

    /// <summary>What <paramref name="artifactKey"/> is, and for a rebuttal the other side's case key and name.</summary>
    private static (GroundedKind Kind, string? OtherCase, string OtherSide)? KindOf(string artifactKey) => artifactKey switch
    {
        MarketsArtifacts.Scan => (GroundedKind.Scan, null, string.Empty),
        MarketsArtifacts.BullCase or MarketsArtifacts.BearCase => (GroundedKind.Case, null, string.Empty),
        MarketsArtifacts.BullRebuttal => (GroundedKind.Rebuttal, MarketsArtifacts.BearCase, "bear"),
        MarketsArtifacts.BearRebuttal => (GroundedKind.Rebuttal, MarketsArtifacts.BullCase, "bull"),
        _ => null,
    };
}

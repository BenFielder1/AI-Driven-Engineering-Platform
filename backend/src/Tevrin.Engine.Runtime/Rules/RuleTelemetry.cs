using System.Diagnostics.Metrics;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>
/// FR-521 (1.0.0): the rule counters, on the <see cref="MeterName"/> meter (the host adds it to its OpenTelemetry metrics):
/// evaluations, findings and limit hits (<c>FORMULA_LIMIT</c>), each tagged with the pack (<see cref="PackTag"/>). An
/// official pack is tagged with its id; a user pack as <see cref="UserPack"/>, since its engine id changes with every edit
/// (a content hash) and would make the tag unbounded. Only ids and counts, never content (NFR-SEC). M95 adds fetch outcomes.
/// </summary>
public static class RuleTelemetry
{
    public const string MeterName = "Tevrin.Engine.Rules";

    public const string PackTag = "tevrin.pack";

    /// <summary>The <see cref="PackTag"/> value of every user pack.</summary>
    public const string UserPack = "user";

    public const string EvaluationsName = "tevrin.rules.evaluations";
    public const string FindingsName = "tevrin.rules.findings";
    public const string LimitHitsName = "tevrin.rules.limit_hits";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Evaluations = Meter.CreateCounter<long>(EvaluationsName, description: "Rule evaluations.");
    private static readonly Counter<long> Findings = Meter.CreateCounter<long>(FindingsName, description: "Findings rule evaluations returned.");
    private static readonly Counter<long> LimitHits = Meter.CreateCounter<long>(LimitHitsName, description: "Rule evaluations stopped by a FORMULA_LIMIT bound.");

    /// <summary>The <see cref="PackTag"/> of engine pack <paramref name="packId"/>.</summary>
    public static string PackOf(string packId) => UserPackIds.IsUserPack(packId) ? UserPack : packId;

    /// <summary>Counts one evaluation of a rule of <paramref name="packId"/> with its <paramref name="result"/>.</summary>
    public static void Record(string packId, CheckRuleResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var pack = new KeyValuePair<string, object?>(PackTag, PackOf(packId));
        Evaluations.Add(1, pack);
        if (result.Findings.Count > 0)
        {
            Findings.Add(result.Findings.Count, pack);
        }

        if (result.LimitHit)
        {
            LimitHits.Add(1, pack);
        }
    }
}

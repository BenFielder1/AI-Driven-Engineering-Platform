using System.Diagnostics.Metrics;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>
/// FR-521 (1.0.0): the rule counters, on the <see cref="MeterName"/> meter (the host adds it to its OpenTelemetry metrics):
/// evaluations, findings and limit hits (<c>FORMULA_LIMIT</c>), each tagged with the pack (<see cref="PackTag"/>). An
/// official pack is tagged with its id; a user pack as <see cref="UserPack"/>, since its engine id changes with every edit
/// (a content hash) and would make the tag unbounded. Only ids and counts, never content (NFR-SEC). FR-515, FR-516 (M95): a
/// computation counts as an evaluation (and a limit hit); a data source run counts in <see cref="FetchesName"/>, tagged with
/// its outcome (<see cref="OutcomeTag"/>: <c>completed</c>, <c>not_found</c>, <c>unavailable</c>, <c>blocked</c>,
/// <c>secret_required</c>, <c>formula_failed</c>).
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
    public const string FetchesName = "tevrin.rules.fetches";

    /// <summary>The tag of a fetch's outcome.</summary>
    public const string OutcomeTag = "tevrin.outcome";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Evaluations = Meter.CreateCounter<long>(EvaluationsName, description: "Rule evaluations.");
    private static readonly Counter<long> Findings = Meter.CreateCounter<long>(FindingsName, description: "Findings rule evaluations returned.");
    private static readonly Counter<long> LimitHits = Meter.CreateCounter<long>(LimitHitsName, description: "Rule evaluations stopped by a FORMULA_LIMIT bound.");
    private static readonly Counter<long> Fetches = Meter.CreateCounter<long>(FetchesName, description: "Data source runs, by outcome.");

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

    /// <summary>FR-515, FR-521: counts one evaluation of a computation of <paramref name="packId"/>.</summary>
    public static void RecordCompute(string packId, ComputeRuleResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var pack = new KeyValuePair<string, object?>(PackTag, PackOf(packId));
        Evaluations.Add(1, pack);
        if (result.LimitHit)
        {
            LimitHits.Add(1, pack);
        }
    }

    /// <summary>FR-618: counts one fill-in of a template rule of <paramref name="packId"/>.</summary>
    public static void RecordRender(string packId, RenderRuleResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var pack = new KeyValuePair<string, object?>(PackTag, PackOf(packId));
        Evaluations.Add(1, pack);
        if (result.LimitHit)
        {
            LimitHits.Add(1, pack);
        }
    }

    /// <summary>FR-516, FR-521: counts one data source run of <paramref name="packId"/> with its outcome.</summary>
    public static void RecordFetch(string packId, DataSourceResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var pack = new KeyValuePair<string, object?>(PackTag, PackOf(packId));
        Evaluations.Add(1, pack);
        Fetches.Add(1, pack, new KeyValuePair<string, object?>(OutcomeTag, result.Outcome.ToWire()));
        if (result.FormulaError?.Code == FormulaErrorCodes.Limit)
        {
            LimitHits.Add(1, pack);
        }
    }
}

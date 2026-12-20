namespace Tevrin.Packs.Markets;

/// <summary>
/// FR-518 (1.0.0, §4.121): the market research rules, embedded as <c>rules/&lt;key&gt;.rule.yaml</c>, and FR-519's aliases
/// from each 0.9.0 guard or handler name they replaced. A run pinned to the 0.9.0 <c>market-research</c> definition runs
/// these rules where it names the old names, and a check rule's findings keep the old name
/// (<c>markets.universe: U2: …</c>). Stay compiled, each because it can't give 0.9.0's findings or artefacts on every input
/// a real run can produce:
/// <list type="bullet">
/// <item><c>markets.price-snapshot</c> (1.1.0 FR-621, re-checked): with M129's per-request bases, fallbacks and
/// <c>fail_when</c>, a data source (the asset from <c>ASSET_BASE_URL</c>, the bars from <c>DATA_BASE_URL</c>, the keys as
/// secret headers) plus a computation would match every snapshot case but one: the bars request's <c>feed</c> query
/// parameter is the operator's <c>MarketData:Alpaca:Feed</c> (<c>iex</c>, or <c>sip</c> with a paid plan), and a data
/// source's params are formulas over the run's inputs: a secret can only be a base or a header. It fails parity rule 1 on
/// <c>FR419_no_bars_is_an_empty_list_and_the_feed_is_configurable</c> (with <c>sip</c> set, the rule would read IEX bars,
/// so the snapshot, the <c>universe</c> veto's U3 bar count and the grade checks, which keep the setting, would read
/// different sessions). Missing: an operator setting (or a secret) as a request param.</item>
/// <item><c>markets.case-grounding</c> (1.1.0 FR-621, re-checked): one name serves five stages (scan, both cases, both
/// rebuttals) and pinned 0.9.0 and 1.0.0 definitions name it on all five, so its alias would be one rule. That rule fails
/// parity rule 2 on <c>FR423_only_a_rebuttal_cites_the_other_case_whose_point_adds_its_numbers</c> and
/// <c>FR423_the_guard_checks_a_rebuttal_against_the_other_sides_case</c>: it can't tell a scan or case (where
/// <c>case:&lt;n&gt;</c> is C1) from a rebuttal, nor a bull rebuttal (checked against <c>bear_case</c>) from a bear one.
/// Missing: the stage's output artifact key as a rule input (e.g. <c>run.output</c>). With it, one rule with
/// <c>bull_case</c> and <c>bear_case</c> as optional named inputs converts it.</item>
/// <item><c>markets.grade</c>: fails parity rule 1 on
/// <c>FR426_example_records_each_return_once_as_reached_then_direction_and_completes</c>: day 1 waits and, while waiting,
/// records <c>return_1d</c> and stores the check's output; a computation that waits (<c>wait_when</c>) stores no output and
/// records no outcome. Also <c>FR426_a_vetoed_run_with_no_decision_record_completes_its_first_check_with_no_request</c>:
/// a computation's data source always sends its request first.</item>
/// </list>
/// So <c>Tevrin.Infrastructure/MarketData/Alpaca</c> keeps its callers and stays (D-1.0.0-51).
/// </summary>
public static class MarketsRules
{
    /// <summary>FR-422, §4.97 U1–U3: the veto on <c>snapshot</c> (was <see cref="MarketsGuardNames.Universe"/>).</summary>
    public const string Universe = "universe";

    /// <summary>FR-425: the <c>decision_record</c>, a computation (was <see cref="MarketsHandlerNames.Record"/>).</summary>
    public const string Record = "record";

    /// <summary>FR-424 K1–K5 (1.1.0 FR-621): validates <c>proposal</c> (was <see cref="MarketsGuardNames.RiskLimits"/>).</summary>
    public const string RiskLimits = "risk-limits";

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } = [Universe, Record, RiskLimits];

    /// <summary>FR-519: each converted 0.9.0 name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [MarketsGuardNames.Universe] = Universe,
        [MarketsHandlerNames.Record] = Record,
        [MarketsGuardNames.RiskLimits] = RiskLimits,
    };
}

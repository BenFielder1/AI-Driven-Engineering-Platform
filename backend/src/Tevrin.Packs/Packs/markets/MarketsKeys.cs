using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Packs.Markets;

/// <summary>FR-421: the agent keys of <c>market-research</c>. Agent keys are unique per pipeline, so the two rebuttal
/// branches have their own keys and share the <c>markets.rebuttal</c> prompt.</summary>
public static class MarketsAgents
{
    public const string Scanner = "scanner";

    public const string BullAnalyst = "bull-analyst";

    public const string BearAnalyst = "bear-analyst";

    public const string BullRebuttal = "bull-rebuttal";

    public const string BearRebuttal = "bear-rebuttal";

    public const string PortfolioManager = "portfolio-manager";

    /// <summary>FR-424: the veto agent bound on <c>propose</c>.</summary>
    public const string RiskManager = "risk-manager";

    /// <summary>FR-427: the 32-day follow-up.</summary>
    public const string PostMortem = "post-mortem";

    public static IReadOnlyList<string> All { get; } =
        [Scanner, BullAnalyst, BearAnalyst, BullRebuttal, BearRebuttal, PortfolioManager, RiskManager, PostMortem];
}

/// <summary>FR-420: the artifact keys of <c>market-research</c>.</summary>
public static class MarketsArtifacts
{
    /// <summary>Project scope, approval required, pinned: the desk's limits and restricted list (§4.99).</summary>
    public const string DeskProfile = "desk_profile";

    /// <summary>Project scope, approval required, pinned: the paper positions the limits count (§4.99).</summary>
    public const string Portfolio = "portfolio";

    /// <summary>The run's input (the webhook trigger's payload): the symbol, sector, pasted news and notes.</summary>
    public const string ResearchRequest = "research_request";

    public const string PriceSnapshot = "price_snapshot";

    public const string Scan = "scan";

    public const string BullCase = "bull_case";

    public const string BearCase = "bear_case";

    public const string BullRebuttal = "bull_rebuttal";

    public const string BearRebuttal = "bear_rebuttal";

    public const string Proposal = "proposal";

    public const string DecisionRecord = "decision_record";

    /// <summary>§4.100: each grade check's output (labelled <c>followup:1d#n</c>).</summary>
    public const string Grade = "grade";

    /// <summary>FR-427: the 32-day post-mortem's output.</summary>
    public const string Postmortem = "postmortem";

    /// <summary>Every artifact is JSON, each with a schema in <c>artifacts/</c>.</summary>
    public static IReadOnlyList<string> Json { get; } =
    [
        DeskProfile, Portfolio, ResearchRequest, PriceSnapshot, Scan, BullCase, BearCase, BullRebuttal, BearRebuttal, Proposal,
        DecisionRecord, Grade, Postmortem,
    ];

    /// <summary>The JSON Schema file a JSON artifact names.</summary>
    public static string SchemaOf(string artifactKey) => artifactKey + ".schema.json";
}

/// <summary>FR-421: the declared outcomes, recorded by <c>markets.grade</c> (FR-426).</summary>
public static class MarketsMetrics
{
    public const string Return1d = "return_1d";

    public const string Return5d = "return_5d";

    public const string Return20d = "return_20d";

    /// <summary><c>probability_brier</c> on <c>propose</c>'s <c>upProbability</c>.</summary>
    public const string Direction20d = "direction_20d";

    public static IReadOnlyList<string> All { get; } = [Return1d, Return5d, Return20d, Direction20d];
}

/// <summary>FR-421: the gates <c>market-research</c> can show: <c>decision_review</c> (strict mode only) and the engine's
/// escalation.</summary>
public static class MarketsGates
{
    public const string DecisionReview = "decision_review";

    public static IReadOnlyList<string> All { get; } = [DecisionReview, EngineGates.Escalation];
}

/// <summary>FR-422–FR-424: the pack's guard names (namespaced by <see cref="MarketsPack.PackId"/>). FR-518 (1.0.0):
/// <see cref="All"/> are the guards that stay compiled; <see cref="Universe"/> is a 0.9.0 name, now an alias of the rule that
/// replaced it (<see cref="MarketsRules.Aliases"/>), which no class implements.</summary>
public static class MarketsGuardNames
{
    /// <summary>§4.97 U1–U3: 0.9.0's veto on <c>snapshot</c>; an alias of <see cref="MarketsRules.Universe"/>.</summary>
    public const string Universe = "markets.universe";

    /// <summary>§4.98 C1–C3: validates <c>scan</c>, the cases and the rebuttals.</summary>
    public const string CaseGrounding = "markets.case-grounding";

    /// <summary>§4.99 K1–K5: 0.9.0's and 1.0.0's check of <c>proposal</c>; an alias of <see cref="MarketsRules.RiskLimits"/>
    /// (1.1.0).</summary>
    public const string RiskLimits = "markets.risk-limits";

    /// <summary>The guards the pack registers (compiled).</summary>
    public static IReadOnlyList<string> All { get; } = [CaseGrounding];
}

/// <summary>FR-422, FR-425, FR-426: the stage handler names. None is external: nothing is traded (FR-425). FR-518 (1.0.0):
/// <see cref="All"/> are the handlers that stay compiled; <see cref="Record"/> is a 0.9.0 name, now an alias of the
/// computation that replaced it (<see cref="MarketsRules.Aliases"/>), which no class implements.</summary>
public static class MarketsHandlerNames
{
    public const string PriceSnapshot = "markets.price-snapshot";

    /// <summary>FR-425: 0.9.0's handler on <c>record</c>; an alias of <see cref="MarketsRules.Record"/>.</summary>
    public const string Record = "markets.record";

    public const string Grade = "markets.grade";

    /// <summary>The handlers the pack registers (compiled).</summary>
    public static IReadOnlyList<string> All { get; } = [PriceSnapshot, Grade];
}

/// <summary>FR-424: the job type of the risk manager's <c>agents:</c> binding (D-0.7.0-42).</summary>
public static class MarketsJobTypes
{
    public const string RiskReview = "markets.risk-review";

    public static IReadOnlyList<string> All { get; } = [RiskReview];
}

/// <summary>FR-418: the prompt template names (from <c>agents/&lt;key&gt;.md</c>, FR-623) and the context names the host
/// supplies.</summary>
public static class MarketsPrompts
{
    public const string Scanner = "markets.scanner";

    public const string BullAnalyst = "markets.bull-analyst";

    public const string BearAnalyst = "markets.bear-analyst";

    /// <summary>FR-421: shared by <c>bull-rebuttal</c> and <c>bear-rebuttal</c>; <c>{{SIDE}}</c> tells them apart.</summary>
    public const string Rebuttal = "markets.rebuttal";

    public const string PortfolioManager = "markets.portfolio-manager";

    public const string RiskManager = "markets.risk-manager";

    public const string PostMortem = "markets.post-mortem";

    /// <summary>FR-421, D-0.9.0-13: the context section that fills a rebuttal's <c>{{SIDE}}</c> (<c>bull</c> or <c>bear</c>).</summary>
    public const string SideContext = "side";

    /// <summary>FR-427: the context section that fills the post-mortem's <c>{{GRADES}}</c> (the newest <c>grade</c> check's
    /// output; a follow-up output isn't a stage input).</summary>
    public const string GradesContext = "grades";

    public static IReadOnlyList<string> All { get; } =
        [Scanner, BullAnalyst, BearAnalyst, Rebuttal, PortfolioManager, RiskManager, PostMortem];

    public static IReadOnlyList<string> ContextNames { get; } = [SideContext, GradesContext];
}

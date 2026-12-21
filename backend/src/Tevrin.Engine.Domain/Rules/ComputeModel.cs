using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-515, FR-516 (1.0.0, §4.120): the names a computation or data source may read besides its inputs and <c>let</c> names,
/// supplied by the place it is named: in a <c>map</c>, <c>item</c> (the item, parsed when it is JSON) and <c>index</c>
/// (zero-based); in a <c>reduce</c>, <c>items</c> (the item outputs, <c>[{ label, content }]</c>). An input or <c>let</c> of
/// the same name hides one. Naming a rule that reads one of them anywhere else is <c>DEF_RULE_INPUT</c>.
/// </summary>
public static class RuleScopeNames
{
    public const string Item = "item";
    public const string Index = "index";
    public const string Items = "items";

    public static IReadOnlyList<string> All { get; } = [Item, Index, Items];
}

/// <summary>FR-515: one named formula, evaluated in order (<c>let</c> names, data source <c>params</c>).</summary>
public sealed record RuleLet(string Name, RuleFormula Formula);

/// <summary>§4.120: how an output artefact is written: <c>indented</c> (2 spaces, <c>\n</c>) or <c>compact</c>.</summary>
public enum RuleOutputFormat
{
    Indented = 0,
    Compact = 1,
}

/// <summary>§4.120: a node of an output tree (<c>output.value</c>, a data source's <c>shape</c>): a formula leaf or a
/// mapping whose keys are written in declared order.</summary>
public abstract record RuleOutputNode;

/// <summary>A leaf: the formula's value is written as is.</summary>
public sealed record RuleOutputFormula(RuleFormula Formula) : RuleOutputNode;

/// <summary>A mapping: each entry's key, then its node, in declared order.</summary>
public sealed record RuleOutputMap(IReadOnlyList<RuleOutputEntry> Entries) : RuleOutputNode;

/// <summary>One key of a <see cref="RuleOutputMap"/>.</summary>
public sealed record RuleOutputEntry(string Name, RuleOutputNode Node);

/// <summary>FR-515: a computation's <c>output</c>: its format and value tree.</summary>
public sealed record ComputeOutput(RuleOutputFormat Format, RuleOutputNode Value);

/// <summary>FR-515: <c>fail_when: { when, message }</c>: the stage fails with the message when <c>when</c> is true.</summary>
public sealed record ComputeFailure(RuleFormula When, MessageTemplate Message);

/// <summary>FR-515: one <c>outcomes</c> entry: the metric, its value formula, and an optional <c>when</c>.</summary>
public sealed record ComputeOutcome(string Metric, RuleFormula Value, RuleFormula? When);

/// <summary>
/// FR-515 (1.0.0, §4.120): a computation. Its <see cref="Lets"/> are evaluated in order, each once, each able to use the
/// inputs and the ones above it; then <see cref="FailWhen"/> (the stage fails with its message), then
/// <see cref="WaitWhen"/> (the stage waits, as a handler returning <c>Waiting</c>: no output, no outcomes), then the
/// <see cref="Output"/> artefact (keys in declared order) and the <see cref="Outcomes"/>. All of its formulas share one
/// budget (§4.117).
/// </summary>
public sealed record ComputeRule(string Key, IReadOnlyList<RuleLet> Lets) : RuleDefinition(Key, UserPackRuleType.Compute)
{
    public ComputeOutput? Output { get; init; }

    public ComputeFailure? FailWhen { get; init; }

    public RuleFormula? WaitWhen { get; init; }

    public IReadOnlyList<ComputeOutcome> Outcomes { get; init; } = [];

    /// <summary>The <see cref="RuleScopeNames"/> its formulas read.</summary>
    public IReadOnlyList<string> PlaceNames { get; init; } = [];
}

/// <summary>§4.120: a data source's <c>base</c>: a fixed <c>https://host</c> URL, or <c>secret("NAME")</c>.</summary>
public sealed record FetchBase(string? Url, string? Secret);

/// <summary>§4.120: a request header: fixed text, or <c>secret("NAME")</c>.</summary>
public sealed record FetchHeader(string Name, string? Text, string? Secret);

/// <summary>
/// FR-516, §4.120: one <c>GET</c> request: its <see cref="Name"/> (its parsed JSON response is that name to later requests
/// and to <c>shape</c>), the <see cref="Path"/> appended to <c>base</c> with <c>{name}</c> placeholders filled from
/// <see cref="Params"/> (percent-encoded; path and query only), its headers, and the statuses that mean "not found".
/// </summary>
public sealed record FetchRequest(string Name, string Path, IReadOnlyList<RuleLet> Params, IReadOnlyList<FetchHeader> Headers, IReadOnlyList<int> NotFound)
{
    /// <summary>FR-619 (1.1.0, §4.130): this request's own <c>base</c>, another fixed https host (or, in an official pack,
    /// a secret); <c>null</c> for the data source's <c>base</c>. So one data source can reach several hosts.</summary>
    public FetchBase? Base { get; init; }

    /// <summary>FR-619: the request sent instead when this one answers a <see cref="NotFound"/> status (a market's slug
    /// that is an event's): its response takes this request's name. Only its own <c>not_found</c> then means "not
    /// found". <c>null</c> when there is none.</summary>
    public FetchRequest? Fallback { get; init; }
}

/// <summary>FR-619 (1.1.0, §4.130): which stage error a data source's <c>fail_when</c> raises.</summary>
public enum FetchFailure
{
    /// <summary><c>FETCH_UNAVAILABLE</c> (or the official rule's own code).</summary>
    Unavailable = 0,

    /// <summary><c>FETCH_NOT_FOUND</c> (or the official rule's own code).</summary>
    NotFound = 1,
}

/// <summary>FR-619: one of a data source's <c>fail_when: { when, message, error? }</c>, checked over the inputs and every
/// response before the shape: when <c>when</c> is true the stage fails with the message, as <see cref="Error"/>.
/// <see cref="At"/> is where it was written (<c>fail_when</c>, or <c>fail_when[i]</c> in the list form, FR-620).</summary>
public sealed record FetchFailWhen(RuleFormula When, MessageTemplate Message, FetchFailure Error)
{
    public string At { get; init; } = "fail_when";
}

/// <summary>FR-619, FR-620: the <c>fail_when</c> that held: its message and which stage error it raises.</summary>
public sealed record FetchFailed(string Message, FetchFailure Error);

/// <summary>FR-517: an official definition's own codes for a data source's failures (<c>error_codes: { not_found,
/// unavailable }</c>).</summary>
public sealed record FetchErrorCodes(string? NotFound, string? Unavailable);

/// <summary>
/// FR-516 (1.0.0, §4.120): a data source: up to 3 HTTPS <c>GET</c> requests made in order, each able to use the responses
/// before it, and an optional <see cref="Shape"/> that turns the responses into the stage's output artefact (without one,
/// the output is <c>{ &lt;name&gt;: &lt;response&gt; … }</c>).
/// </summary>
public sealed record FetchRule(string Key, FetchBase Base, IReadOnlyList<FetchRequest> Requests) : RuleDefinition(Key, UserPackRuleType.Fetch)
{
    public RuleOutputNode? Shape { get; init; }

    public RuleOutputFormat Format { get; init; } = RuleOutputFormat.Indented;

    public FetchErrorCodes? ErrorCodes { get; init; }

    /// <summary>FR-619, FR-620 (1.1.0): <c>fail_when</c>, in order (empty when there is none): the single form is a list of
    /// one, and the list form holds 1 to <see cref="RuleParser.MaxFailWhen"/>. The first that holds fails the stage.</summary>
    public IReadOnlyList<FetchFailWhen> FailWhen { get; init; } = [];

    /// <summary>The <see cref="RuleScopeNames"/> its formulas read.</summary>
    public IReadOnlyList<string> PlaceNames { get; init; } = [];

    /// <summary>Every request it may send, in order, each followed by its fallback.</summary>
    public IEnumerable<FetchRequest> AllRequests => Requests.SelectMany(r => r.Fallback is { } f ? [r, f] : new[] { r });

    /// <summary>The base request <paramref name="request"/> is sent to: its own, else the data source's.</summary>
    public FetchBase BaseOf(FetchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Base ?? Base;
    }

    /// <summary>The secrets it names (every <c>base</c> and header), distinct, sorted.</summary>
    public IReadOnlyList<string> SecretNames =>
        [.. new[] { Base.Secret }.Concat(AllRequests.SelectMany(r => r.Headers.Select(h => h.Secret).Append(r.Base?.Secret))).OfType<string>()
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>FR-619: each fixed host it reaches (<c>null</c> for a secret base) with the secrets it sends there, in order
    /// of first use: what a pack's secrets are confirmed for and its listing shows.</summary>
    public IReadOnlyList<(string? Host, IReadOnlyList<string> Secrets)> Hosts =>
        [.. AllRequests
            .Select(r => (Base: BaseOf(r), Request: r))
            .GroupBy(x => x.Base.Url is { } url ? Packs.PackSecretHosts.HostOf(url) : null)
            .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.SelectMany(x => x.Request.Headers.Select(h => h.Secret).Append(x.Base.Secret)).OfType<string>()
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]))];
}

/// <summary>FR-517: where a rule comes from, which decides the fields it may use: an official pack's rule file may map
/// fetch failures to its own codes (<c>error_codes</c>) and take its <c>base</c> from a secret; a user pack's may not
/// (<c>DEF_USER_PACK_FIELD</c>).</summary>
public enum RuleOrigin
{
    User = 0,
    Official = 1,
}

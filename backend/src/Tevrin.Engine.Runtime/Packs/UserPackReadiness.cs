using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-455, FR-467: a pack secret as readiness sees it: whether it has a value and the hosts an Owner confirmed
/// (never the value).</summary>
public sealed record PackSecretState(string Name, bool HasValue, IReadOnlyList<string> ConfirmedHosts);

/// <summary>FR-467: one pipeline's diagnostic counts.</summary>
public sealed record PipelineReadiness(string Key, string Title, UserPackPipelineMode Mode, int Errors, int Warnings);

/// <summary>FR-467, FR-514: one rule's problem count (each failing example is one).</summary>
public sealed record RuleReadiness(string Key, string Title, int Errors);

/// <summary>FR-467, §4.122: the hosts tools send secret <see cref="Name"/> to that no Owner has confirmed.</summary>
public sealed record UnconfirmedSecretHosts(string Name, IReadOnlyList<string> Hosts);

/// <summary>
/// FR-467 (1.0.0): what the engine project's Overview checklist shows. Pure over the pack's content and secret states.
/// <list type="bullet">
/// <item><see cref="Pipelines"/>: each pipeline's error and warning counts, in key order. Every diagnostic is an error
/// today (no rule reports warnings yet), so <c>warnings</c> is 0.</item>
/// <item><see cref="UnusedComponents"/>: agents, artefact templates, tools, flows and (M94) rules no pipeline uses (what
/// <see cref="UserPackUsage"/> counts, so an agent only a flow arranges is unused until a pipeline places the flow), by
/// kind then key.</item>
/// <item><see cref="Rules"/> (FR-514, M94): each rule's problem count, in key order.</item>
/// <item><see cref="MissingSecrets"/>: the secrets tools name that have no value; <see cref="UnconfirmedSecretHosts"/>: the
/// hosts a secret with a value would be sent to that aren't confirmed (§4.122; a call there is refused).</item>
/// <item><see cref="CanRun"/>: at least one pipeline compiles (FR-466: a draft run's snapshot holds the valid pipelines)
/// and no rule has a problem; <see cref="CanPublish"/>: every pipeline compiles, every rule agrees with its examples and no
/// secret is missing (FR-522: a consumer-provided secret may have no publisher value).</item>
/// </list>
/// </summary>
public sealed record UserPackReadiness(
    IReadOnlyList<PipelineReadiness> Pipelines,
    IReadOnlyList<PackComponentRef> UnusedComponents,
    IReadOnlyList<string> MissingSecrets,
    IReadOnlyList<UnconfirmedSecretHosts> UnconfirmedSecretHosts,
    bool CanRun,
    bool CanPublish)
{
    /// <summary>FR-514: each rule's problem count, in key order.</summary>
    public IReadOnlyList<RuleReadiness> Rules { get; init; } = [];

    public static UserPackReadiness Of(
        UserPackContent content, IReadOnlyList<PackSecretState> secrets, OfficialPackNames official, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(official);
        var compiled = UserPackCompiler.Compile(content, slug: null, official, cancellationToken);
        var pipelines = content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new PipelineReadiness(p.Key, p.Title, p.Mode, compiled.Diagnostics.Count(d => d.Pipeline == p.Key), 0))
            .ToList();

        var users = UserPackUsage.UsersOf(content);
        var unused = new List<PackComponentRef>();
        void Unused(PackComponentKind kind, IEnumerable<string> keys) =>
            unused.AddRange(keys.Order(StringComparer.Ordinal).Where(k => users.PipelinesOf(kind, k).Count == 0).Select(k => new PackComponentRef(kind, k)));
        Unused(PackComponentKind.Agent, content.Agents.Select(a => a.Key));
        Unused(PackComponentKind.ArtifactTemplate, content.Artifacts.Select(a => a.Key));
        Unused(PackComponentKind.Tool, content.Tools.Select(t => t.Key));
        Unused(PackComponentKind.Flow, content.Flows.Select(f => f.Key));
        Unused(PackComponentKind.Rule, content.Rules.Select(r => r.Key));
        var rules = content.Rules.OrderBy(r => r.Key, StringComparer.Ordinal)
            .Select(r => new RuleReadiness(r.Key, r.Title, compiled.RuleDiagnostics.Count(d => d.Rule == r.Key)))
            .ToList();

        var byName = secrets.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // FR-455, FR-516: the secrets the tools and data sources use; an unset one is flagged, so a run can't start without it.
        var uses = PackSecretUses.Of(content.Tools, content.Rules);
        var used = PackSecretUses.Names(uses);
        var missing = used.Where(n => byName.GetValueOrDefault(n) is not { HasValue: true }).ToList();
        var unconfirmed = used
            .Where(n => byName.GetValueOrDefault(n) is { HasValue: true })
            .Select(n => new UnconfirmedSecretHosts(n, PackSecretHosts.Unconfirmed(uses, n, byName[n].ConfirmedHosts)))
            .Where(u => u.Hosts.Count > 0)
            .ToList();

        // FR-522 (M101): a consumer-provided secret needs no publisher value to publish (consumers bring their own).
        var consumerProvided = content.Secrets.Where(s => s.ProvidedBy == UserPackSecretProvider.Consumer).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var blocking = missing.Count(n => !consumerProvided.Contains(n));
        return new UserPackReadiness(pipelines, unused, missing, unconfirmed, compiled.CanRun, compiled.CanPublish(blocking)) { Rules = rules };
    }
}

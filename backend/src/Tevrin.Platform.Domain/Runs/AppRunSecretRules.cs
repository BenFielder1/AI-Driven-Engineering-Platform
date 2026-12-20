using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Domain.Runs;

/// <summary>
/// FR-524, §4.122 (1.0.0, M103): which of a pinned version's secrets an app's run start must check, and the refusal. A
/// secret blocks a start only when a stage of the pipeline can reach it: a tool an agent of the pipeline is offered
/// (<c>agent.tools</c>, the bindings' <c>tools</c>) or a data source a stage runs (<c>fetch:&lt;key&gt;</c>). Its hosts are
/// every host the version sends it to (§4.122's definition), so a value confirmed for fewer is refused.
/// </summary>
public static class AppRunSecretRules
{
    /// <summary>The names of the secrets <paramref name="pipeline"/>'s stages can reach, sorted.</summary>
    public static IReadOnlyList<string> Reachable(
        PipelineDefinition pipeline, IReadOnlyDictionary<string, UserPackTool> tools, IEnumerable<RuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(rules);
        var list = rules.ToList();
        var fetches = list.OfType<FetchRule>().ToDictionary(r => r.Key, StringComparer.Ordinal);
        var computes = list.OfType<ComputeRule>().ToDictionary(r => r.Key, StringComparer.Ordinal);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var stage in pipeline.AllStages)
        {
            foreach (var tool in (stage.Agent?.Tools ?? []).Concat(stage.Agents.SelectMany(b => b.Tools)))
            {
                if (tools.TryGetValue(tool, out var found))
                {
                    names.UnionWith(found.SecretNames);
                }
            }

            foreach (var handler in stage.AllHandlers().Concat(stage.ConstructHandlers()))
            {
                if (RuleHandlers.Parse(handler) is { Type: UserPackRuleType.Fetch } rule && fetches.TryGetValue(rule.Key, out var fetch))
                {
                    names.UnionWith(fetch.SecretNames);
                }
                else if (RuleHandlers.Parse(handler) is { Type: UserPackRuleType.Compute } compute && computes.TryGetValue(compute.Key, out var computation))
                {
                    // FR-620: a computation's data sources run in its stage.
                    foreach (var source in (computation.Inputs?.Entries ?? []).Where(e => e.Kind == DeclaredInputKind.Fetch))
                    {
                        if (source.Rule is not null && fetches.TryGetValue(source.Rule, out var input))
                        {
                            names.UnionWith(input.SecretNames);
                        }
                    }
                }
            }
        }

        return [.. names];
    }

    /// <summary>
    /// FR-524: the uses a start checks: each reachable secret with who provides it, the app's stored value (by its
    /// confirmed hosts; <c>null</c> when not set) and the hosts the version sends it to.
    /// </summary>
    public static IReadOnlyList<SecretUseFacts> Uses(
        IReadOnlyList<string> reachable,
        IReadOnlyList<ListingSecret> versionSecrets,
        IReadOnlyDictionary<string, IReadOnlyList<string>> consumerConfirmedHosts)
    {
        ArgumentNullException.ThrowIfNull(reachable);
        ArgumentNullException.ThrowIfNull(versionSecrets);
        ArgumentNullException.ThrowIfNull(consumerConfirmedHosts);
        var byName = versionSecrets.ToDictionary(s => s.Name, StringComparer.Ordinal);
        return [.. reachable.Select(name =>
        {
            var secret = byName.GetValueOrDefault(name);
            return new SecretUseFacts(
                name,
                secret?.ProvidedBy ?? UserPackSecretProvider.Publisher,
                consumerConfirmedHosts.TryGetValue(name, out var hosts) ? new ConsumerSecretFacts(hosts) : null,
                secret?.Hosts ?? []);
        })];
    }

    /// <summary>409 <c>SECRET_REQUIRED</c> naming <paramref name="names"/> (the details are the names, the problem's
    /// <c>secrets[]</c>), or <c>null</c> when none is missing.</summary>
    public static DomainError? Refusal(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count == 0
            ? null
            : new DomainError(
                EngineErrorCodes.SecretRequired,
                $"This workflow needs your own credentials: {string.Join(", ", names)}. Add them under Apps → Access.")
            {
                Details = names,
            };
    }
}

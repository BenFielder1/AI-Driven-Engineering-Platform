using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Runtime.Pipelines;

/// <summary>
/// Parsed stored definitions by hash, with their pack (singleton): a hash's content never changes, so it is read and parsed
/// once (§8), and a run pinned to a stored-only hash doesn't query <c>pipeline_definitions</c> on every move.
/// </summary>
public sealed class PipelineDefinitionCache
{
    private readonly ConcurrentDictionary<string, StoredPipelineDefinition> _byHash = new(StringComparer.Ordinal);

    public bool TryGet(string hash, out StoredPipelineDefinition stored) => _byHash.TryGetValue(hash, out stored!);

    public void Add(string hash, StoredPipelineDefinition stored) => _byHash.TryAdd(hash, stored);
}

/// <summary>A stored definition's pack and parsed model.</summary>
public sealed record StoredPipelineDefinition(string PackId, PipelineDefinition Definition);

/// <summary>A pinned definition and whether this build can run it.</summary>
public sealed record ResolvedDefinition(string Hash, string PackId, PipelineDefinition Definition, bool Available);

/// <summary>
/// FR-299, FR-301: a run's pinned definition by hash: the registered definition, else the stored canonical JSON in
/// <c>pipeline_definitions</c> (checked against its hash, parsed once and cached). A definition is available when it is
/// registered, or when every guard, handler and tool it names is registered in this build (§6
/// <c>DEFINITION_UNAVAILABLE</c>). FR-519 (1.0.0): a stored definition's guard and handler names that its pack aliases to
/// the rules that replaced them resolve as those rules (<see cref="RuleAliases"/>).
/// </summary>
public sealed class PipelineDefinitionResolver(
    PipelineRegistryHost registryHost, IEngineDbContext db, PipelineDefinitionCache cache, Packs.UserPackRuns? userPacks = null)
{
    /// <summary>
    /// FR-464 (1.0.0): <paramref name="run"/>'s pinned definition. A run of a user pack resolves from its pinned version's
    /// snapshot only (definition, and through <see cref="ResolvedDefinition.PackId"/> its prompts and schemas), so editing
    /// the pack never changes it; <c>null</c> when the version is missing, doesn't match its hash or doesn't hold the run's
    /// pipeline at the run's hash. Every other run resolves by hash (<see cref="ResolveAsync(string, CancellationToken)"/>).
    /// </summary>
    public async Task<ResolvedDefinition?> ResolveAsync(PipelineRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.PackVersionId is not { } versionId)
        {
            return await ResolveAsync(run.DefinitionHash, cancellationToken);
        }

        if (userPacks is null || await userPacks.LoadVersionAsync(versionId, cancellationToken) is not { } version
            || !version.Pipelines.TryGetValue(run.PipelineId, out var loaded)
            || !string.Equals(loaded.Hash, run.DefinitionHash, StringComparison.Ordinal))
        {
            return null;
        }

        // A user pack names no guard or handler, and its tools come from its version (M91), so it is always runnable.
        return new ResolvedDefinition(run.DefinitionHash, version.EnginePackId, loaded.Definition!, true);
    }

    /// <summary>
    /// The definition with <paramref name="hash"/> as a run pinned to it resolves it: in user pack version
    /// <paramref name="packVersionId"/> when one is given (always runnable, as <see cref="ResolveAsync(PipelineRun, CancellationToken)"/>),
    /// else <see cref="ResolveAsync(string, CancellationToken)"/>.
    /// </summary>
    public async Task<ResolvedDefinition?> ResolveAsync(string hash, Guid? packVersionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hash);
        if (packVersionId is not { } versionId)
        {
            return await ResolveAsync(hash, cancellationToken);
        }

        if (userPacks is null || await userPacks.LoadVersionAsync(versionId, cancellationToken) is not { } version
            || version.Pipelines.Values.FirstOrDefault(p => string.Equals(p.Hash, hash, StringComparison.Ordinal)) is not { Definition: { } definition })
        {
            return null;
        }

        return new ResolvedDefinition(hash, version.EnginePackId, definition, true);
    }

    /// <summary>The definition with <paramref name="hash"/>, or <c>null</c> when it is neither registered nor stored
    /// (or the stored row doesn't match its hash or doesn't parse).</summary>
    public async Task<ResolvedDefinition?> ResolveAsync(string hash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hash);
        var registry = registryHost.Registry;
        if (registry?.GetByHash(hash) is { Definition: { } registered } loaded)
        {
            return new ResolvedDefinition(hash, loaded.PackId, registered, true);
        }

        if (!cache.TryGet(hash, out var stored))
        {
            var record = await db.PipelineDefinitions.AsNoTracking()
                .Where(d => d.Hash == hash)
                .Select(d => new { d.PackId, d.CanonicalJson })
                .FirstOrDefaultAsync(cancellationToken);
            if (record is null || ParseStored(hash, record.CanonicalJson) is not { } parsed)
            {
                // Not cached: a missing row may be stored later, and a row that doesn't match its hash is never usable.
                return null;
            }

            stored = new StoredPipelineDefinition(record.PackId, parsed);
            cache.Add(hash, stored);
        }

        // FR-519: an official pack's aliased guard and handler names run the rules that replaced them.
        var definition = registry?.WithAliases(stored.Definition, stored.PackId) ?? stored.Definition;
        return new ResolvedDefinition(hash, stored.PackId, definition, IsRunnable(registry, definition, stored.PackId));
    }

    /// <summary>Every registered pipeline's current valid definition.</summary>
    public IReadOnlyList<LoadedPipelineDefinition> Registered() =>
        registryHost.Registry is { } registry ? [.. registry.Definitions.Where(d => d.IsValid)] : [];

    /// <summary>A stored definition's canonical JSON parsed, or <c>null</c> when it isn't JSON, doesn't match
    /// <paramref name="hash"/> (§4.50) or doesn't parse.</summary>
    public static PipelineDefinition? ParseStored(string hash, string storedJson)
    {
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(storedJson);
        try
        {
            using var document = JsonDocument.Parse(storedJson);
            var canonical = StoredDefinitions.Canonical(document.RootElement);
            if (!string.Equals(StoredDefinitions.HashOf(canonical), hash, StringComparison.Ordinal))
            {
                return null;
            }

            // DefinitionHash.CanonicalJson is valid loader input and reads back to the same model.
            return PipelineDefinitionLoader.Parse(canonical).Definition;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>§6 <c>DEFINITION_UNAVAILABLE</c>: whether every guard (in <c>requires</c>, <c>validate</c> and
    /// <c>loop.requires</c>), handler and tool <paramref name="definition"/> names is registered, and (FR-513) every rule it
    /// names is a runnable check rule of pack <paramref name="packId"/>; never without a registry.</summary>
    public static bool IsRunnable(PipelineRegistry? registry, PipelineDefinition definition, string? packId = null) =>
        registry is not null && MissingNames(registry, definition, packId).Count == 0;

    /// <summary>
    /// FR-277 acceptance: the guards, handlers and tools <paramref name="definition"/> names that <paramref name="registry"/>
    /// doesn't register, as <c>guard:&lt;name&gt;</c>, <c>handler:&lt;name&gt;</c> and <c>tool:&lt;name&gt;</c> (distinct,
    /// in stage order), for the <c>DEFINITION_UNAVAILABLE</c> log. Empty when the definition is runnable. FR-513: then the
    /// rules it names that pack <paramref name="packId"/> can't run there, as <c>rule:&lt;key&gt;</c>
    /// (<see cref="RuleReferences.Unrunnable"/>; every named rule when no pack is given). FR-519: a guard or handler name
    /// the pack aliases to a rule counts as that rule (<see cref="PipelineRegistry.WithAliases"/>).
    /// </summary>
    public static IReadOnlyList<string> MissingNames(PipelineRegistry registry, PipelineDefinition definition, string? packId = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(definition);
        definition = registry.WithAliases(definition, packId);
        var missing = new List<string>();
        void Check(PipelineComponentKind kind, string prefix, string name)
        {
            var label = $"{prefix}:{name}";
            if (!registry.Registers(kind, name) && !missing.Contains(label, StringComparer.Ordinal))
            {
                missing.Add(label);
            }
        }

        // FR-343: parallel branch stages too; FR-344, FR-346: veto and disagreement guards.
        foreach (var stage in definition.AllStages)
        {
            var guards = stage.Requires.OfType<GuardRequirement>().Select(r => r.Guard)
                .Concat(stage.Validate.Select(v => v.Guard).OfType<string>()) // FR-350: an agent entry has no guard
                .Concat(stage.Loop?.Requires.OfType<GuardRequirement>().Select(r => r.Guard) ?? [])
                .Concat(stage.Agents.SelectMany(b => b.Validate).Select(v => v.Guard).OfType<string>()) // D-0.7.0-44: the bindings' own checks
                .Concat(stage.Veto.Select(v => v.Guard).OfType<string>())
                .Concat(stage.Aggregate?.DisagreementGuard is { } disagreement ? [disagreement] : [])
                .Concat(stage.Conversation?.Stop?.Guard is { } stop ? [stop] : []); // FR-356: the conversation's stop guard
            foreach (var guard in guards)
            {
                Check(PipelineComponentKind.Guard, "guard", guard);
            }

            // D-0.7.0-43: the primary handler, then the secondary ones.
            // FR-355: then the map and reduce handlers (their agents are bindings, whose tools follow).
            // FR-515, FR-516: a compute: or fetch: reference is a rule, checked with the rules below.
            foreach (var handler in stage.AllHandlers().Concat(stage.ConstructHandlers()).Where(h => !RuleHandlers.IsRule(h)))
            {
                Check(PipelineComponentKind.StageHandler, "handler", handler);
            }

            // D-0.7.0-42: the secondary agents' tools too.
            foreach (var tool in (stage.Agent?.Tools ?? []).Concat(stage.Agents.SelectMany(b => b.Tools)))
            {
                Check(PipelineComponentKind.Tool, "tool", tool);
            }
        }

        var rules = packId is null ? Rules.PackRuleSet.Empty.Rules : registry.RulesOf(packId).Rules;
        missing.AddRange(RuleReferences.Unrunnable(definition, rules).Select(r => "rule:" + r));
        return missing;
    }
}

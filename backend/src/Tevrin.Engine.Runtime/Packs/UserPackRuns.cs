using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>A draft run about to start: the pack, the snapshot it will pin and the pipeline's loaded definition.</summary>
public sealed record UserPackDraftRun(Guid PackId, PackSnapshot Snapshot, UserPackVersion Version, LoadedPipelineDefinition Pipeline);

/// <summary>A user pack's pipelines that compile now (FR-466: those can run), and whether every pipeline compiles.</summary>
public sealed record UserPackDraftPipelines(IReadOnlyList<LoadedPipelineDefinition> Pipelines, bool PackValid);

/// <summary>
/// FR-463, FR-464, FR-466 (1.0.0): the database pack source. Compiles an engine project's user pack for a draft run
/// (<see cref="PrepareDraftAsync"/>), stores the snapshot as a <c>draft</c> version when its hash isn't stored
/// (<see cref="StoreDraftAsync"/>), and loads a pinned version for a run (<see cref="LoadVersionAsync"/>), cached by content
/// hash (<see cref="UserPackVersionCache"/>). A user pack can't shadow an official pipeline id, guard, handler or tool:
/// the user-pack rules refuse each (<see cref="UserPackDefinitionRules"/>), and a user pack's ids are looked up only
/// for its own project's runs. Without an <see cref="IUserPackStore"/> there are no user packs.
/// </summary>
public sealed class UserPackRuns(PipelineRegistryHost registryHost, UserPackVersionCache cache, IUserPackStore? store = null)
{
    /// <summary>
    /// The draft run of <paramref name="pipelineId"/> in <paramref name="projectId"/>'s user pack: <c>null</c> when the
    /// project has no user pack; <c>NOT_FOUND</c> when the pack has no such pipeline; <c>PACK_INVALID</c> (details: that
    /// pipeline's diagnostics) when it doesn't compile. Other pipelines' errors don't matter: the snapshot holds only the
    /// pipelines that compile (FR-466, M92).
    /// </summary>
    public async Task<Result<UserPackDraftRun>?> PrepareDraftAsync(Guid projectId, string pipelineId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pipelineId);
        if (store is null || await store.FindDraftAsync(projectId, cancellationToken) is not { } draft)
        {
            return null;
        }

        if (!draft.Content.Pipelines.Any(p => string.Equals(p.Key, pipelineId, StringComparison.Ordinal)))
        {
            return Result.Failure<UserPackDraftRun>(new DomainError(EngineErrorCodes.NotFound, $"Pipeline '{pipelineId}' was not found."));
        }

        // FR-466: a draft run compiles in the builder, where a pipeline's id is its key (§4.105).
        var compiled = UserPackCompiler.Compile(draft.Content, slug: null, OfficialNames(), cancellationToken);
        if (!compiled.Definitions.ContainsKey(pipelineId) || !compiled.CanRun)
        {
            return Result.Failure<UserPackDraftRun>(Invalid(compiled.DiagnosticsOf(pipelineId), compiled.RuleDiagnostics));
        }

        var version = UserPackVersion.FromSnapshot(compiled.Snapshot!)
            ?? throw new InvalidOperationException("A compiled pack's snapshot didn't load.");
        version = cache.Add(version);
        return version.Pipelines.TryGetValue(pipelineId, out var loaded)
            ? Result.Success(new UserPackDraftRun(draft.PackId, compiled.Snapshot!, version, loaded))
            : Result.Failure<UserPackDraftRun>(new DomainError(EngineErrorCodes.NotFound, $"Pipeline '{pipelineId}' was not found."));
    }

    /// <summary>
    /// FR-466: the pipelines of <paramref name="projectId"/>'s user pack that compile now, in key order (a pipeline with
    /// diagnostics is left out; <see cref="UserPackDraftPipelines.PackValid"/> says whether every pipeline compiles), or
    /// <c>null</c> when the project has no user pack. Their pack id is always the draft snapshot's version
    /// (<c>user.&lt;content hash&gt;</c>), and the version is cached so its schemas resolve; with no valid pipeline the list
    /// is empty.
    /// </summary>
    public async Task<UserPackDraftPipelines?> DraftPipelinesAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if (store is null || await store.FindDraftAsync(projectId, cancellationToken) is not { } draft)
        {
            return null;
        }

        var compiled = UserPackCompiler.Compile(draft.Content, slug: null, OfficialNames(), cancellationToken);
        if (!compiled.CanRun || UserPackVersion.FromSnapshot(compiled.Snapshot!) is not { } version)
        {
            return new UserPackDraftPipelines([], false);
        }

        version = cache.Add(version);
        return new UserPackDraftPipelines([.. version.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value)], compiled.IsValid);
    }

    /// <summary>FR-463: the <c>draft</c> version the run pins (stored when its hash isn't yet), inside the caller's
    /// transaction.</summary>
    public async Task<Guid> StoreDraftAsync(UserPackDraftRun draft, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var versionStore = store ?? throw new InvalidOperationException("No user pack store is registered.");
        var id = await versionStore.StoreDraftVersionAsync(draft.PackId, draft.Snapshot.ContentHash, draft.Snapshot.Json, now, cancellationToken);
        cache.Add(id, draft.Version);
        return id;
    }

    /// <summary>
    /// FR-464: the pinned version <paramref name="versionId"/>, from the cache or else its stored snapshot written
    /// canonically again and checked against its content hash; <c>null</c> when it is missing or doesn't match its hash.
    /// </summary>
    public async Task<UserPackVersion?> LoadVersionAsync(Guid versionId, CancellationToken cancellationToken)
    {
        if (cache.TryGet(versionId, out var cached))
        {
            return cached;
        }

        if (store is null || await store.FindVersionAsync(versionId, cancellationToken) is not { } stored)
        {
            return null;
        }

        if (PackSnapshot.FromStored(stored.Snapshot) is not { } snapshot
            || !string.Equals(snapshot.ContentHash, stored.ContentHash, StringComparison.Ordinal)
            || UserPackVersion.FromSnapshot(snapshot) is not { } version)
        {
            // Not cached: a version whose content doesn't match its hash is never usable.
            return null;
        }

        return cache.Add(versionId, version);
    }

    /// <summary>FR-464, FR-465: the names the official packs registered: pipeline ids, guards, handlers and tools.</summary>
    public OfficialPackNames OfficialNames()
    {
        if (registryHost.Registry is not { } registry)
        {
            return OfficialPackNames.Empty;
        }

        IReadOnlyCollection<string> Names(Func<PackRegistration, IEnumerable<string>> fromPack, PipelineComponentKind kind) =>
            [.. registry.Packs.SelectMany(fromPack)
                .Concat(registry.Components.Where(c => c.Kind == kind).Select(c => c.Name))
                .Distinct(StringComparer.Ordinal)];

        return new OfficialPackNames
        {
            PipelineIds = [.. registry.Definitions.Where(d => d.Definition is not null).Select(d => d.Definition!.Pipeline).Distinct(StringComparer.Ordinal)],
            Guards = Names(p => p.Guards, PipelineComponentKind.Guard),
            Handlers = Names(p => p.Handlers, PipelineComponentKind.StageHandler),
            Tools = Names(p => p.Tools, PipelineComponentKind.Tool),
        };
    }

    /// <summary>409 <c>PACK_INVALID</c> with each diagnostic as a detail (<c>CODE at pipeline:path: message</c>).</summary>
    public static DomainError Invalid(IReadOnlyList<UserPackDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new DomainError(EngineErrorCodes.PackInvalid, "Fix the pipeline's errors first.") { Details = [.. diagnostics.Select(d => d.ToString())] };
    }

    /// <summary>FR-514: 409 <c>PACK_INVALID</c> with the pipeline's diagnostics, then every rule problem (a failing example
    /// is <c>RULE_EXAMPLE_FAILED at rules.&lt;key&gt;:examples.&lt;name&gt;: …</c>). When only rules block the run, the
    /// title names them (M94 review).</summary>
    public static DomainError Invalid(IReadOnlyList<UserPackDiagnostic> diagnostics, IReadOnlyList<UserPackRuleDiagnostic> rules)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(rules);
        var error = diagnostics.Count == 0 && rules.Count > 0 ? new DomainError(EngineErrorCodes.PackInvalid, RulesTitle(rules)) : Invalid(diagnostics);
        return error with { Details = [.. diagnostics.Select(d => d.ToString()), .. rules.Select(r => r.ToString())] };
    }

    /// <summary>"Rule 'has-note''s examples fail; …" when every problem is a failing example, else "Rule 'x' has problems; …";
    /// several rules are listed.</summary>
    private static string RulesTitle(IReadOnlyList<UserPackRuleDiagnostic> rules)
    {
        var names = rules.Select(r => r.Rule).Distinct(StringComparer.Ordinal).ToList();
        var named = names.Count == 1 ? $"Rule '{names[0]}'" : "Rules " + string.Join(", ", names.Select(n => $"'{n}'"));
        return rules.All(r => r.Code == RuleErrorCodes.ExampleFailed)
            ? $"{named}: examples fail. Fix the rule or its examples first."
            : $"{named}: the definition has problems. Fix it first.";
    }
}

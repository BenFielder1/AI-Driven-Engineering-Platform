using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>A draft run about to start: the pack, the snapshot it will pin and the pipeline's loaded definition.</summary>
public sealed record UserPackDraftRun(Guid PackId, PackSnapshot Snapshot, UserPackVersion Version, LoadedPipelineDefinition Pipeline);

/// <summary>A user pack's pipelines as its draft compiles now, and whether the whole pack is valid (so can run).</summary>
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
    /// project has no user pack; <c>NOT_FOUND</c> when the pack has no such pipeline; <c>PACK_INVALID</c> (details: every
    /// diagnostic) when any pipeline of the pack doesn't compile, since the snapshot holds them all.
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
        var compiled = UserPackCompiler.Compile(draft.Content, slug: null, OfficialNames());
        if (!compiled.IsValid)
        {
            return Result.Failure<UserPackDraftRun>(Invalid(compiled.Diagnostics));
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
    /// diagnostics is left out; <see cref="UserPackDraftPipelines.PackValid"/> says whether the whole pack can run), or
    /// <c>null</c> when the project has no user pack. When the pack is valid their pack id is the version's
    /// (<c>user.&lt;content hash&gt;</c>) and the version is cached, so its schemas resolve; otherwise it is
    /// <see cref="UserPackIds.Prefix"/> alone.
    /// </summary>
    public async Task<UserPackDraftPipelines?> DraftPipelinesAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if (store is null || await store.FindDraftAsync(projectId, cancellationToken) is not { } draft)
        {
            return null;
        }

        var compiled = UserPackCompiler.Compile(draft.Content, slug: null, OfficialNames());
        if (compiled.IsValid && UserPackVersion.FromSnapshot(compiled.Snapshot!) is { } version)
        {
            version = cache.Add(version);
            return new UserPackDraftPipelines([.. version.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value)], true);
        }

        var packId = UserPackIds.Prefix.TrimEnd('.');
        return new UserPackDraftPipelines(
            [.. compiled.Definitions.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d =>
                new LoadedPipelineDefinition(packId, d.Key, d.Value, DefinitionHash.Compute(d.Value), DefinitionHash.CanonicalJson(d.Value), []))],
            false);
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
}

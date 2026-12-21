using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-463, FR-464, FR-466 (1.0.0): draft runs of a user pack and the versions they pin.</summary>
public sealed class UserPackRunsTests
{
    private static readonly Guid ProjectId = Guid.CreateVersion7();
    private static readonly Guid PackId = Guid.CreateVersion7();

    private static PipelineRegistryHost Host() => new([new FixturePack()], [], Array.Empty<JobHandlerRegistration>());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR463_editing_the_pack_never_changes_a_started_run_and_two_runs_pin_different_versions()
    {
        var store = new FakeStore { Content = Content };
        var runs = new UserPackRuns(Host(), new UserPackVersionCache(), store);

        // Run 1 at snapshot A.
        var first = (await runs.PrepareDraftAsync(ProjectId, "triage", Ct))!.Value;
        var firstVersion = await runs.StoreDraftAsync(first, DateTimeOffset.UnixEpoch, Ct);

        // The writer's prompt changes (prompt version 1 → 2); run 2 at snapshot B.
        store.Content = Content with { Agents = [Writer with { Prompt = "Write a short post from {{brief}}.", PromptVersion = 2 }, Editor] };
        var second = (await runs.PrepareDraftAsync(ProjectId, "triage", Ct))!.Value;
        var secondVersion = await runs.StoreDraftAsync(second, DateTimeOffset.UnixEpoch, Ct);

        Assert.NotEqual(firstVersion, secondVersion);
        Assert.Equal(2, store.Versions.Count);

        // A fresh process (empty cache) reads each run's version from its stored snapshot only.
        var fresh = new UserPackRuns(Host(), new UserPackVersionCache(), store);
        using var db = new OfflineEngineDbContext();
        var resolver = new PipelineDefinitionResolver(Host(), db, new PipelineDefinitionCache(), fresh);
        var runA = Run(firstVersion, first.Pipeline.Hash!);
        var runB = Run(secondVersion, second.Pipeline.Hash!);
        var resolvedA = await resolver.ResolveAsync(runA, Ct);
        var resolvedB = await resolver.ResolveAsync(runB, Ct);

        Assert.Equal("user." + first.Snapshot.ContentHash, resolvedA!.PackId);
        Assert.Equal("user." + second.Snapshot.ContentHash, resolvedB!.PackId);
        var versionA = await fresh.LoadVersionAsync(firstVersion, Ct);
        var versionB = await fresh.LoadVersionAsync(secondVersion, Ct);
        Assert.Equal(UserPackAgents.TemplateSource(Writer.Prompt, 1), versionA!.Prompts["writer"]);
        Assert.Equal(UserPackAgents.TemplateSource("Write a short post from {{brief}}.", 2), versionB!.Prompts["writer"]);
    }

    /// <summary>FR-464, FR-624: a handler stage of a run pinned to a user pack version (a project copy's compute, fetch or
    /// built-in stage) resolves its definition through that version, as the run does, with the version's pack id (so its
    /// rules are the version's) and runnable; another version that doesn't hold the hash resolves nothing.</summary>
    [Fact]
    public async Task FR464_FR624_a_handler_stage_resolves_the_definition_of_the_runs_pinned_version()
    {
        var store = new FakeStore { Content = Content };
        var runs = new UserPackRuns(Host(), new UserPackVersionCache(), store);
        var draft = (await runs.PrepareDraftAsync(ProjectId, "triage", Ct))!.Value;
        var versionId = await runs.StoreDraftAsync(draft, DateTimeOffset.UnixEpoch, Ct);
        using var db = new OfflineEngineDbContext();
        var resolver = new PipelineDefinitionResolver(Host(), db, new PipelineDefinitionCache(), runs);

        var resolved = await resolver.ResolveAsync(draft.Pipeline.Hash!, versionId, Ct);

        Assert.NotNull(resolved);
        Assert.Equal(("user." + draft.Snapshot.ContentHash, true, "triage"), (resolved.PackId, resolved.Available, resolved.Definition.Pipeline));
        Assert.Null(await resolver.ResolveAsync(draft.Pipeline.Hash!, Guid.CreateVersion7(), Ct));
        Assert.Null(await resolver.ResolveAsync("not-a-hash-of-this-version", versionId, Ct));
    }

    [Fact]
    public async Task FR463_the_same_content_stores_one_draft_version()
    {
        var store = new FakeStore { Content = Content };
        var runs = new UserPackRuns(Host(), new UserPackVersionCache(), store);

        var a = await runs.StoreDraftAsync((await runs.PrepareDraftAsync(ProjectId, "triage", Ct))!.Value, DateTimeOffset.UnixEpoch, Ct);
        var b = await runs.StoreDraftAsync((await runs.PrepareDraftAsync(ProjectId, "triage", Ct))!.Value, DateTimeOffset.UnixEpoch, Ct);

        Assert.Equal(a, b);
        Assert.Single(store.Versions);
    }

    [Fact]
    public async Task FR466_an_invalid_pack_is_PACK_INVALID_with_its_diagnostics()
    {
        var yaml = Edit("  - id: review\n    title: Review\n    status: review\n",
            "  - id: review\n    title: Review\n    status: review\n    validate:\n      - { guard: careers.cv-traceability }\n");
        var store = new FakeStore { Content = Content with { Pipelines = [Triage with { Yaml = yaml }] } };
        var runs = new UserPackRuns(Host(), new UserPackVersionCache(), store);

        var prepared = await runs.PrepareDraftAsync(ProjectId, "triage", Ct);

        Assert.Equal("PACK_INVALID", prepared!.Error!.Code);
        Assert.NotEmpty(prepared.Error.Details);
        Assert.Empty(store.Versions);
    }

    [Fact]
    public async Task FR466_a_valid_pipeline_runs_while_another_has_two_errors_which_is_PACK_INVALID_alone()
    {
        var broken = new UserPackPipeline("broken", "Broken", UserPackPipelineMode.Canvas,
            """{ "nodes": [{ "id": "solo", "type": "agent", "data": { "agent": "ghost" } }] }""", null);
        var store = new FakeStore { Content = Content with { Pipelines = [Triage, broken] } };
        var runs = new UserPackRuns(Host(), new UserPackVersionCache(), store);

        var valid = await runs.PrepareDraftAsync(ProjectId, "triage", Ct);
        var invalid = await runs.PrepareDraftAsync(ProjectId, "broken", Ct);
        var listed = await runs.DraftPipelinesAsync(ProjectId, Ct);

        Assert.True(valid!.IsSuccess);
        Assert.Equal(["triage"], UserPackVersion.FromSnapshot(valid.Value.Snapshot)!.Pipelines.Keys);
        Assert.Equal("PACK_INVALID", invalid!.Error!.Code);
        Assert.Equal(2, invalid.Error.Details.Count);
        Assert.All(invalid.Error.Details, d => Assert.Contains(" at broken:", d, StringComparison.Ordinal));
        Assert.Equal(["triage"], listed!.Pipelines.Select(p => p.Definition!.Pipeline));
        Assert.False(listed.PackValid);
        Assert.StartsWith("user.", listed.Pipelines[0].PackId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR464_a_project_without_a_user_pack_or_pipeline_finds_nothing()
    {
        var none = new UserPackRuns(Host(), new UserPackVersionCache(), new FakeStore());
        var noStore = new UserPackRuns(Host(), new UserPackVersionCache());
        var some = new UserPackRuns(Host(), new UserPackVersionCache(), new FakeStore { Content = Content });

        Assert.Null(await none.PrepareDraftAsync(ProjectId, "triage", Ct));
        Assert.Null(await noStore.PrepareDraftAsync(ProjectId, "triage", Ct));
        Assert.Equal("NOT_FOUND", (await some.PrepareDraftAsync(ProjectId, "ghost", Ct))!.Error!.Code);
    }

    [Fact]
    public async Task FR464_a_version_whose_snapshot_doesnt_match_its_hash_does_not_resolve()
    {
        var store = new FakeStore { Content = Content };
        var runs = new UserPackRuns(Host(), new UserPackVersionCache(), store);
        var draft = (await runs.PrepareDraftAsync(ProjectId, "triage", Ct))!.Value;
        var id = await runs.StoreDraftAsync(draft, DateTimeOffset.UnixEpoch, Ct);
        store.Versions[id] = store.Versions[id] with { ContentHash = new string('0', 64) };

        var fresh = new UserPackRuns(Host(), new UserPackVersionCache(), store);
        using var db = new OfflineEngineDbContext();
        var resolver = new PipelineDefinitionResolver(Host(), db, new PipelineDefinitionCache(), fresh);

        Assert.Null(await fresh.LoadVersionAsync(id, Ct));
        Assert.Null(await resolver.ResolveAsync(Run(id, draft.Pipeline.Hash!), Ct));
    }

    [Fact]
    public async Task FR466_the_draft_pipelines_list_the_compiling_ones_with_the_versions_pack_id()
    {
        var cache = new UserPackVersionCache();
        var valid = await new UserPackRuns(Host(), cache, new FakeStore { Content = Content }).DraftPipelinesAsync(ProjectId, Ct);
        var broken = Content with { Pipelines = [Triage, new UserPackPipeline("broken", "Broken", UserPackPipelineMode.Yaml, null, "pipeline: [oops")] };
        var invalid = await new UserPackRuns(Host(), cache, new FakeStore { Content = broken }).DraftPipelinesAsync(ProjectId, Ct);

        var pipeline = Assert.Single(valid!.Pipelines);
        Assert.True(valid.PackValid);
        Assert.StartsWith("user.", pipeline.PackId, StringComparison.Ordinal);
        Assert.True(cache.TryGet(pipeline.PackId, out _));
        Assert.False(invalid!.PackValid);
        // The broken pipeline is left out of the snapshot, so the version is the valid pack's (same content hash).
        Assert.Equal(("triage", pipeline.PackId, pipeline.Hash), (Assert.Single(invalid.Pipelines).Definition!.Pipeline, invalid.Pipelines[0].PackId, invalid.Pipelines[0].Hash));
        Assert.Null(await new UserPackRuns(Host(), cache, new FakeStore()).DraftPipelinesAsync(ProjectId, Ct));
    }

    [Fact]
    public void FR464_the_official_names_come_from_the_registry()
    {
        var names = new UserPackRuns(Host(), new UserPackVersionCache()).OfficialNames();

        Assert.Contains(FixturePack.ReportConsistentGuard, names.Guards);
        Assert.NotEmpty(names.PipelineIds);
    }

    private static PipelineRun Run(Guid versionId, string hash) => new()
    {
        ProjectId = ProjectId,
        PipelineId = "triage",
        DefinitionHash = hash,
        PackVersionId = versionId,
    };

    private sealed class FakeStore : IUserPackStore
    {
        public UserPackContent? Content { get; set; }

        public Dictionary<Guid, StoredUserPackVersion> Versions { get; } = [];

        public Task<UserPackDraft?> FindDraftAsync(Guid projectId, CancellationToken cancellationToken) =>
            Task.FromResult(Content is null ? null : new UserPackDraft(PackId, null, Content));

        public Task<Guid> StoreDraftVersionAsync(Guid packId, string contentHash, string snapshot, DateTimeOffset now, CancellationToken cancellationToken)
        {
            var existing = Versions.Values.FirstOrDefault(v => v.ContentHash == contentHash);
            if (existing is not null)
            {
                return Task.FromResult(existing.Id);
            }

            var id = Guid.CreateVersion7();
            Versions[id] = new StoredUserPackVersion(id, contentHash, snapshot);
            return Task.FromResult(id);
        }

        public Task<StoredUserPackVersion?> FindVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
            Task.FromResult(Versions.GetValueOrDefault(versionId));
    }
}

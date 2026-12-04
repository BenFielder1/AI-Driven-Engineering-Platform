using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>FR-452, FR-455, FR-459, FR-463, FR-464, §4.104, §5: the user pack tables (M89UserPacks) against real PostgreSQL 18.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class PackSchemaTests(TevrinApiFactory factory)
{
    private const string PackVersionId = "PackVersionId";

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static readonly string HashA = new('a', 64);

    private static readonly string HashB = new('b', 64);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR452_FR455_FR459_components_store_wire_values_and_keys_are_unique_per_pack()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var (_, pack) = await UserPackProjectAsync(db);

        db.PackAgents.Add(Agent(pack.Id, "triage"));
        db.PackArtifactTemplates.Add(new PackArtifactTemplate
        {
            PackId = pack.Id,
            Key = "summary",
            Title = "Summary",
            Format = UserPackArtifactFormat.Json,
            Schema = """{"type":"object"}""",
            Approval = ArtifactApproval.AutoLock,
            Cascade = CascadeMode.SelfAndDownstream,
            Input = true,
            Scope = ArtifactScope.Project,
        });
        db.PackTools.Add(new PackTool
        {
            PackId = pack.Id,
            Key = "lookup",
            Title = "Lookup",
            Description = "Looks a customer up.",
            InputSchema = """{"type":"object"}""",
            Method = "POST",
            Url = "https://api.acme.test/customers/{id}",
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer {{secret.CRM_TOKEN}}" },
            Tier = ToolTier.Write,
        });
        db.PackSecrets.Add(new PackSecret
        {
            PackId = pack.Id,
            Name = "CRM_TOKEN",
            ProvidedBy = PackSecretProvider.Either,
            ValueEncrypted = "cipher-value",
            Last4 = "a1b2",
            UpdatedAt = Now,
        });
        db.PackFlows.Add(new PackFlow { PackId = pack.Id, Key = "review-debate", Title = "Debate", Kind = UserPackFlowKind.Debate, Config = """{"branches":2}""" });
        db.PackPipelines.Add(new PackPipeline { PackId = pack.Id, Key = "triage", Title = "Triage", Mode = UserPackPipelineMode.Canvas, Canvas = """{"nodes":[]}""" });
        await db.SaveChangesAsync(Ct);

        Assert.Equal(
            "json|auto_lock|self_and_downstream|project|write|either|debate|canvas",
            await db.Database.SqlQuery<string>(
                $"""
                SELECT t.format || '|' || t.approval || '|' || t.cascade || '|' || t.scope || '|' || o.tier || '|' || s.provided_by
                       || '|' || f.kind || '|' || p.mode AS "Value"
                FROM pack_artifact_templates t, pack_tools o, pack_secrets s, pack_flows f, pack_pipelines p
                WHERE t.pack_id = {pack.Id} AND o.pack_id = {pack.Id} AND s.pack_id = {pack.Id} AND f.pack_id = {pack.Id} AND p.pack_id = {pack.Id}
                """).SingleAsync(Ct));

        db.ChangeTracker.Clear();
        var agent = await db.PackAgents.AsNoTracking().SingleAsync(a => a.PackId == pack.Id, Ct);
        Assert.Equal(["lookup"], agent.Tools);
        Assert.Equal(1, agent.PromptVersion);
        var tool = await db.PackTools.AsNoTracking().SingleAsync(t => t.PackId == pack.Id, Ct);
        Assert.Equal("Bearer {{secret.CRM_TOKEN}}", tool.Headers["Authorization"]);

        db.PackAgents.Add(Agent(pack.Id, "triage"));
        await AssertRejectedAsync(db, PostgresErrorCodes.UniqueViolation, "ix_pack_agents_pack_id_key");

        db.PackSecrets.Add(new PackSecret { PackId = pack.Id, Name = "CRM_TOKEN", UpdatedAt = Now });
        await AssertRejectedAsync(db, PostgresErrorCodes.UniqueViolation, "ix_pack_secrets_pack_id_name");

        db.PackTools.Add(new PackTool { PackId = pack.Id, Key = "other", Title = "Other", Method = "TRACE", Url = "https://api.acme.test/" });
        await AssertRejectedAsync(db, PostgresErrorCodes.CheckViolation, "ck_pack_tools_method");

        // The same key in another pack is fine.
        var (_, other) = await UserPackProjectAsync(db);
        db.PackAgents.Add(Agent(other.Id, "triage"));
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task FR463_S4_104_a_draft_is_stored_once_per_hash_and_a_published_version_number_once_per_pack()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var (_, pack) = await UserPackProjectAsync(db);

        db.PackVersions.Add(Version(pack.Id, PackVersionState.Draft, null, HashA));
        await db.SaveChangesAsync(Ct);

        db.PackVersions.Add(Version(pack.Id, PackVersionState.Draft, null, HashA));
        await AssertRejectedAsync(db, PostgresErrorCodes.UniqueViolation, "ux_pack_versions_pack_id_content_hash_draft");

        // A published version always gets its own row, even with a draft's hash.
        db.PackVersions.Add(Version(pack.Id, PackVersionState.Published, "1.0.0", HashA));
        await db.SaveChangesAsync(Ct);

        db.PackVersions.Add(Version(pack.Id, PackVersionState.Published, "1.0.0", HashB));
        await AssertRejectedAsync(db, PostgresErrorCodes.UniqueViolation, "ux_pack_versions_pack_id_version");

        db.PackVersions.Add(Version(pack.Id, PackVersionState.Draft, "1.0.1", HashB));
        await AssertRejectedAsync(db, PostgresErrorCodes.CheckViolation, "ck_pack_versions_state_version");

        db.PackVersions.Add(Version(pack.Id, PackVersionState.Published, null, HashB));
        await AssertRejectedAsync(db, PostgresErrorCodes.CheckViolation, "ck_pack_versions_state_version");

        Assert.Equal(
            "draft,published",
            await db.Database.SqlQuery<string>(
                $"SELECT string_agg(state, ',' ORDER BY state) AS \"Value\" FROM pack_versions WHERE pack_id = {pack.Id}").SingleAsync(Ct));
    }

    [Fact]
    public async Task FR452_FR464_deleting_the_authoring_project_deletes_its_pack_unless_another_project_pins_a_version()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var (project, pack) = await UserPackProjectAsync(db);
        db.PackAgents.Add(Agent(pack.Id, "triage"));
        db.PackSecrets.Add(new PackSecret { PackId = pack.Id, Name = "CRM_TOKEN", UpdatedAt = Now });
        db.PackPipelines.Add(new PackPipeline { PackId = pack.Id, Key = "triage", Title = "Triage", Mode = UserPackPipelineMode.Yaml, Yaml = "pipeline: triage" });
        var draft = Version(pack.Id, PackVersionState.Draft, null, HashA);
        var published = Version(pack.Id, PackVersionState.Published, "1.0.0", HashA);
        db.PackVersions.AddRange(draft, published);
        await db.SaveChangesAsync(Ct);

        // The project's own run pins the draft; a run of another project pins the published version.
        var hash = await ProjectApi.SdlcDefinitionHashAsync(factory, db);
        var coach = await db.Packs.AsNoTracking().SingleAsync(p => p.Kind == PackKind.Official && p.Slug == "coach", Ct);
        var consumer = EngineProject(coach.Id);
        db.Projects.Add(consumer);
        var own = Run(project.Id, hash);
        var foreign = Run(consumer.Id, hash);
        db.PipelineRuns.AddRange(own, foreign);
        db.Entry(own).Property(PackVersionId).CurrentValue = draft.Id;
        db.Entry(foreign).Property(PackVersionId).CurrentValue = published.Id;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        Assert.Equal(
            draft.Id,
            await db.PipelineRuns.AsNoTracking().Where(r => r.Id == own.Id).Select(r => EF.Property<Guid?>(r, PackVersionId)).SingleAsync(Ct));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Projects.Where(p => p.Id == project.Id).ExecuteDeleteAsync(Ct));
        var pg = error as PostgresException ?? Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "fk_pipeline_runs_pack_versions_pack_version_id"), (pg.SqlState, pg.ConstraintName));
        Assert.True(await db.Packs.AnyAsync(p => p.Id == pack.Id, Ct));

        // Once no other project's run pins a version, the project takes its pack, components, versions and runs with it.
        await db.PipelineRuns.Where(r => r.Id == foreign.Id).ExecuteDeleteAsync(Ct);
        await db.Projects.Where(p => p.Id == project.Id).ExecuteDeleteAsync(Ct);

        Assert.False(await db.Packs.AnyAsync(p => p.Id == pack.Id, Ct));
        Assert.False(await db.PackAgents.AnyAsync(a => a.PackId == pack.Id, Ct));
        Assert.False(await db.PackSecrets.AnyAsync(s => s.PackId == pack.Id, Ct));
        Assert.False(await db.PackPipelines.AnyAsync(p => p.PackId == pack.Id, Ct));
        Assert.False(await db.PackVersions.AnyAsync(v => v.PackId == pack.Id, Ct));
        Assert.False(await db.PipelineRuns.AnyAsync(r => r.Id == own.Id, Ct));
        Assert.True(await db.Packs.AnyAsync(p => p.Id == coach.Id, Ct));
    }

    [Fact]
    public async Task FR464_S4_104_a_stored_snapshot_reads_back_from_jsonb_with_its_content_hash()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var store = scope.ServiceProvider.GetRequiredService<Tevrin.Engine.Runtime.Packs.IUserPackStore>();
        var (_, pack) = await UserPackProjectAsync(db);

        // jsonb reorders keys (shorter first) and keeps a decimal's scale; plain decimals and distinct keys round-trip.
        const string Schema = """{"type":"object","properties":{"score":{"type":"number","minimum":-1.50,"maximum":10}},"zz":"é ✓","a":[0.25,3]}""";
        Assert.Null(StoredJson.Problem(Schema));
        var content = new UserPackContent
        {
            Agents = [new UserPackAgent("writer", "Writer", "", "Line one\n<!-- user -->\n\"Quoted\" text.", 3, null, [])],
            Artifacts = [new UserPackArtifactTemplate("score", "Score", UserPackArtifactFormat.Json, Schema, null, ArtifactApproval.Required, CascadeMode.None, false, ArtifactScope.Run)],
        };
        var snapshot = PackSnapshot.From(content, new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal));

        var id = await store.StoreDraftVersionAsync(pack.Id, snapshot.ContentHash, snapshot.Json, Now, Ct);
        var stored = await store.FindVersionAsync(id, Ct);

        Assert.NotEqual(snapshot.Json, stored!.Snapshot);
        Assert.Equal(snapshot.ContentHash, PackSnapshot.FromStored(stored.Snapshot)!.ContentHash);
    }

    [Theory]
    [InlineData("""{"n":1e3}""")]
    [InlineData("""{"n":1E-2}""")]
    [InlineData("""{"n":-0}""")]
    [InlineData("""{"a":1,"a":2}""")]
    public async Task FR464_S4_104_jsonb_changes_what_StoredJson_refuses(string json)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();

        var roundTripped = await db.Database.SqlQuery<string>($"SELECT CAST(CAST({json} AS jsonb) AS text) AS \"Value\"").SingleAsync(Ct);

        Assert.NotNull(StoredJson.Problem(json));
        Assert.NotEqual(
            PackSnapshot.FromStored($$"""{"x":{{json}}}""")?.ContentHash,
            PackSnapshot.FromStored($$"""{"x":{{roundTripped}}}""")?.ContentHash);
    }

    /// <summary>An engine project and the user pack it authors (they reference each other: the pack is stored first, then
    /// the project, then the pack's <c>project_id</c>).</summary>
    private static async Task<(Project Project, PackRecord Pack)> UserPackProjectAsync(TevrinDbContext db)
    {
        var pack = new PackRecord { Kind = PackKind.User, Title = "Acme triage", CreatedAt = Now };
        db.Packs.Add(pack);
        await db.SaveChangesAsync(Ct);
        var project = EngineProject(pack.Id);
        db.Projects.Add(project);
        await db.SaveChangesAsync(Ct);
        pack.ProjectId = project.Id;
        await db.SaveChangesAsync(Ct);
        return (project, pack);
    }

    private static Project EngineProject(Guid packId) => new()
    {
        Name = "Acme triage",
        Slug = $"acme-{Guid.NewGuid():N}",
        Idea = string.Empty,
        Kind = ProjectKind.Engine,
        PackId = packId,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private static PackAgent Agent(Guid packId, string key) => new()
    {
        PackId = packId,
        Key = key,
        Title = "Triage",
        Description = "Sorts incoming requests.",
        Prompt = "# Triage\n\n{{inputs}}",
        Tools = ["lookup"],
    };

    private static PackVersion Version(Guid packId, PackVersionState state, string? version, string hash) => new()
    {
        PackId = packId,
        State = state,
        Version = version,
        ContentHash = hash,
        Snapshot = """{"format":1}""",
        PublishedAt = state == PackVersionState.Draft ? null : Now,
        CreatedAt = Now,
    };

    private static PipelineRun Run(Guid projectId, string definitionHash) => new()
    {
        ProjectId = projectId,
        PipelineId = "triage",
        DefinitionHash = definitionHash,
        CurrentStage = "triage",
        PackStatus = "active",
        Status = GenericRunStatus.Active,
        ApprovalMode = ApprovalMode.Advisory,
        StartedAt = Now,
    };

    private static async Task AssertRejectedAsync(TevrinDbContext db, string sqlState, string constraint)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        var pg = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal((sqlState, constraint), (pg.SqlState, pg.ConstraintName));
        db.ChangeTracker.Clear();
    }
}

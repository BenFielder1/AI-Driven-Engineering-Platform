using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Access;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Triggers;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-444, §4.102 (1.0.0 M86): the move of an SDLC project's coach and careers runs into engine projects. Before 1.0.0 an
/// SDLC project could hold them; the test builds that state in the database (runs, and a coach webhook created through
/// the API then pointed at the SDLC project), runs the move, and checks §4.102's example.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class EngineProjectMoveTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR444_4_102_Impulse_moves_into_a_coach_and_a_careers_engine_project_once_and_its_webhook_still_starts_runs()
    {
        // "Impulse": Ana Owner, Raj Viewer (the fixture also has a Contributor), its SDLC run.
        using var impulse = await ProjectApi.FixtureAsync(factory);
        var id = impulse.Project.Id;
        var name = impulse.Project.Name;

        // A coach webhook (and the locked athlete profile its runs pin), made where the API allows it, then moved to Impulse.
        using var staging = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);
        var profile = $"{staging.Path}/pipelines/{CoachPack.PipelineId}/artifacts/{CoachArtifacts.AthleteProfile}";
        var version = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await staging.Contributor.Client.PostAsJsonAsync($"{profile}/versions", new { content = new { name = "Ana", baselineWeeklyKm = 45 } }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(await staging.Owner.Client.PostAsync($"{profile}/versions/{version.Version}/lock", null, Ct));
        var webhook = await ProjectApi.ReadAsync<CreatedPipelineWebhookDto>(
            await staging.Owner.Client.PostAsJsonAsync($"{staging.Path}/pipeline-webhooks", new { pipelineId = CoachPack.PipelineId }, Ct),
            HttpStatusCode.Created);

        // One coach run had a gate: its decision event names only the gate, and a reminder about it is still queued.
        var gateId = Guid.CreateVersion7();
        var decisionId = Guid.CreateVersion7();
        var reminderId = Guid.CreateVersion7();
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.PipelineWebhooks.Where(w => w.Id == webhook.Id).ExecuteUpdateAsync(s => s.SetProperty(w => w.ProjectId, id), Ct);
            await db.Artifacts.Where(a => a.ProjectId == staging.Project.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.ProjectId, id), Ct);
            await SeedRunsAsync(db, id, CoachPack.PipelineId, 4, gateId, decisionId, reminderId);
            await SeedRunsAsync(db, id, CareersPack.ApplicationPipelineId, 2);
        });

        var scopes = EngineProjectMoveRunner.ScopesFrom(factory.Services.GetRequiredService<PipelineRegistry>());
        var moves = await ProjectApi.WithDbAsync(factory, db => EngineProjectMoveRunner.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct));

        var mine = moves.Where(m => m.SourceProjectId == id).ToList();
        Assert.Equal(2, mine.Count);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            Assert.Equal([SdlcPack.PipelineId], await db.PipelineRuns.Where(r => r.ProjectId == id).Select(r => r.PipelineId).ToListAsync(Ct));
            Assert.Equal(2, await db.EngineProjectMoves.CountAsync(m => m.SourceProjectId == id, Ct));
            var sourceMembers = await Members(db, id);
            foreach (var move in mine)
            {
                var engine = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == move.EngineProjectId, Ct);
                var pack = await db.Packs.AsNoTracking().SingleAsync(p => p.Id == engine.PackId, Ct);
                Assert.Equal((ProjectKind.Engine, $"{name} · {pack.Title}"), (engine.Kind, engine.Name));
                Assert.Equal(sourceMembers, await Members(db, engine.Id));
                var runs = await db.PipelineRuns.CountAsync(r => r.ProjectId == engine.Id, Ct);
                if (pack.Slug == CoachPack.PackId)
                {
                    Assert.Equal(4, runs);
                    Assert.Equal(engine.Id, (await db.PipelineWebhooks.AsNoTracking().SingleAsync(w => w.Id == webhook.Id, Ct)).ProjectId);
                    Assert.Equal(engine.Id, (await db.ApprovalGates.AsNoTracking().SingleAsync(g => g.Id == gateId, Ct)).ProjectId);
                    Assert.Equal(engine.Id, (await db.Events.AsNoTracking().SingleAsync(e => e.Id == decisionId, Ct)).ProjectId);
                    var reminder = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == reminderId, Ct);
                    Assert.Equal(engine.Id, reminder.ProjectId);
                    Assert.Equal(engine.Id.ToString(), JsonDocument.Parse(reminder.Payload).RootElement.GetProperty("projectId").GetString());
                }
                else
                {
                    Assert.Equal((CareersPack.PackId, 2), (pack.Slug, runs));
                }
            }
        });

        // Running the move again changes nothing.
        var again = await ProjectApi.WithDbAsync(factory, db => EngineProjectMoveRunner.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct));
        Assert.DoesNotContain(again, m => m.SourceProjectId == id);
        Assert.Equal(2, await ProjectApi.WithDbAsync(factory, db => db.EngineProjectMoves.CountAsync(m => m.SourceProjectId == id, Ct)));

        // The old webhook id and secret start a run in the new coach project.
        using var anonymous = factory.CreateClient();
        var body = JsonSerializer.Serialize(new { sessions = new[] { new { date = "2026-11-17", type = "easy run", intensity = "easy", distanceKm = 10 } } });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/hooks/pipelines/{webhook.Id}")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) { Headers = { { "Content-Type", "application/json" } } },
        };
        request.Headers.Add(PipelineWebhookSignature.SignatureHeader, PipelineWebhookSignature.Header(webhook.Secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Encoding.UTF8.GetBytes(body)));
        request.Headers.Add(PipelineWebhookSignature.DeliveryHeader, Guid.NewGuid().ToString());
        var accepted = await ProjectApi.ReadAsync<PipelineWebhookAcceptedDto>(await anonymous.SendAsync(request, Ct), HttpStatusCode.Accepted);
        var started = await ProjectApi.WithDbAsync(factory, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == accepted.RunId, Ct));
        var coachMove = await ProjectApi.WithDbAsync(factory, db =>
            db.EngineProjectMoves.AsNoTracking().SingleAsync(m => m.SourceProjectId == id && db.Packs.Any(p => p.Id == m.PackId && p.Slug == CoachPack.PackId), Ct));
        Assert.Equal((coachMove.EngineProjectId, CoachPack.PipelineId), (started.ProjectId, started.PipelineId));
    }

    [Fact]
    public async Task FR444_rows_of_a_moved_pack_written_on_the_SDLC_project_later_are_moved_into_the_recorded_engine_project()
    {
        using var impulse = await ProjectApi.FixtureAsync(factory);
        var id = impulse.Project.Id;
        await ProjectApi.WithDbAsync(factory, db => SeedRunsAsync(db, id, CoachPack.PipelineId, 1));
        var scopes = EngineProjectMoveRunner.ScopesFrom(factory.Services.GetRequiredService<PipelineRegistry>());
        var move = Assert.Single(
            await ProjectApi.WithDbAsync(factory, db => EngineProjectMoveRunner.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct)),
            m => m.SourceProjectId == id);

        // A replica still on the old version writes another coach run on Impulse; the next start moves it, with no new move.
        await ProjectApi.WithDbAsync(factory, db => SeedRunsAsync(db, id, CoachPack.PipelineId, 1));
        var again = await ProjectApi.WithDbAsync(factory, db => EngineProjectMoveRunner.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct));

        Assert.DoesNotContain(again, m => m.SourceProjectId == id);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            Assert.Equal(0, await db.PipelineRuns.CountAsync(r => r.ProjectId == id && r.PipelineId == CoachPack.PipelineId, Ct));
            Assert.Equal(2, await db.PipelineRuns.CountAsync(r => r.ProjectId == move.EngineProjectId, Ct));
            Assert.Equal(1, await db.EngineProjectMoves.CountAsync(m => m.SourceProjectId == id, Ct));
        });
    }

    /// <summary>Completed runs of <paramref name="pipelineId"/> on the project; with a gate id, the first run has an approved
    /// gate, its decision event and a queued reminder notification about it.</summary>
    private static async Task SeedRunsAsync(
        TevrinDbContext db, Guid projectId, string pipelineId, int count, Guid? gateId = null, Guid? decisionId = null, Guid? reminderId = null)
    {
        var hash = (await db.PipelineRuns.AsNoTracking().FirstAsync(r => r.ProjectId == projectId && r.PipelineId == SdlcPack.PipelineId, Ct)).DefinitionHash;
        var runs = Enumerable.Range(0, count).Select(_ => new PipelineRun
        {
            ProjectId = projectId,
            PipelineId = pipelineId,
            DefinitionHash = hash,
            CurrentStage = "done",
            PackStatus = "completed",
            Status = GenericRunStatus.Completed,
            ApprovalMode = ApprovalMode.Advisory,
            StartedAt = DateTimeOffset.UtcNow,
        }).ToList();
        db.PipelineRuns.AddRange(runs);
        if (gateId is { } gate)
        {
            var now = DateTimeOffset.UtcNow;
            db.ApprovalGates.Add(new ApprovalGate
            {
                Id = gate,
                ProjectId = projectId,
                PipelineRunId = runs[0].Id,
                Type = "approve_plan",
                Status = GateStatus.Approved,
                DecidedAt = now,
                CreatedAt = now,
            });
            db.Events.Add(new AuditEvent { Id = decisionId!.Value, ProjectId = projectId, Type = "GATE_APPROVED", Payload = $$"""{"gateId":"{{gate}}"}""", Actor = "test", CreatedAt = now });
            db.Jobs.Add(new Tevrin.Engine.Domain.Entities.Job
            {
                Id = reminderId!.Value,
                ProjectId = projectId,
                Type = EngineJobTypes.Notification,
                Payload = $$"""{"projectId":"{{projectId}}","type":"gate_reminder","sourceId":"{{gate}}"}""",
                RunAfter = now.AddHours(1),
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(Ct);
    }

    private static async Task<List<(Guid, ProjectRole)>> Members(TevrinDbContext db, Guid projectId) =>
        [.. (await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId).Select(m => new { m.UserId, m.Role }).ToListAsync(Ct))
            .Select(m => (m.UserId, m.Role))
            .OrderBy(m => m.UserId)];
}

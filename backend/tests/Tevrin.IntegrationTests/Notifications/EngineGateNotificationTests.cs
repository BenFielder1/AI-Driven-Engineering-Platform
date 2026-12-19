using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Approvals;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Coach;

namespace Tevrin.IntegrationTests.Notifications;

/// <summary>
/// FR-613 (1.1.0): approval emails with one-time links, the 24-hour reminder and the overdue notice sit behind the engine's
/// gate hook (<c>IGateNotifications</c>), so they work for an engine project's gates as for a Build project's; an app's
/// gates notify the app's owner.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class EngineGateNotificationTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WebApplicationFactory<Program> App => NotificationTestApp.For(factory).Factory;

    [Fact]
    public async Task FR613_An_engine_project_gate_pending_for_24_hours_gives_its_Owners_one_reminder()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(App, CoachPack.PackId);
        var id = fixture.Project.Id;
        var (runId, gateId) = await PendingGateAsync(id, DateTimeOffset.UtcNow.AddHours(-25));

        await NotificationJobs.RunGateTimersAsync(App);
        await NotificationJobs.RunGateTimersAsync(App);

        var stored = await NotificationScenario.GateAsync(App, gateId);
        Assert.NotNull(stored.RemindedAt);
        Assert.False(stored.Overdue);
        var job = Assert.Single(await LifecycleSeed.NotificationJobsAsync(App, id));
        Assert.Equal(new NotificationJobPayload(id, NotificationType.GateReminder, gateId), TevrinJson.Deserialize<NotificationJobPayload>(job.Payload));

        await NotificationJobs.RunQueuedAsync(App, id);
        var reminder = Assert.Single(await NotificationJobs.InAppAsync(App, id));
        Assert.Equal((fixture.Owner.User!.Id, "gate_reminder", $"/engine/{id}/runs/{runId}"), (reminder.UserId, reminder.Type, reminder.Link));
        Assert.StartsWith("Reminder", reminder.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR613_An_engine_project_gate_pending_for_72_hours_is_overdue_with_an_event_and_a_notice_and_stays_pending()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(App, CoachPack.PackId);
        var id = fixture.Project.Id;
        var (_, gateId) = await PendingGateAsync(id, DateTimeOffset.UtcNow.AddHours(-73));

        await NotificationJobs.RunGateTimersAsync(App);
        await NotificationJobs.RunGateTimersAsync(App);

        var stored = await NotificationScenario.GateAsync(App, gateId);
        Assert.Equal((true, GateStatus.Pending), (stored.Overdue, stored.Status));
        Assert.Single(await LifecycleSeed.EventsAsync(App, id, EventTypes.GateOverdue));
        var job = Assert.Single(await LifecycleSeed.NotificationJobsAsync(App, id));
        Assert.Equal(new NotificationJobPayload(id, NotificationType.GateOverdue, gateId), TevrinJson.Deserialize<NotificationJobPayload>(job.Payload));
        await NotificationJobs.RunQueuedAsync(App, id);
        Assert.Equal(("gate_overdue", fixture.Owner.User!.Id), Assert.Single(await NotificationJobs.InAppAsync(App, id)) is var n ? (n.Type, n.UserId) : default);
    }

    [Fact]
    public async Task FR613_An_engine_project_gate_announced_by_the_hook_sends_its_Owners_one_time_links_to_its_run()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(App, CoachPack.PackId);
        var id = fixture.Project.Id;
        var (runId, gateId) = await PendingGateAsync(id, DateTimeOffset.UtcNow, announce: true);

        Assert.Single(await LifecycleSeed.EventsAsync(App, id, EventTypes.GateCreated));
        await NotificationJobs.RunQueuedAsync(App, id);

        var required = Assert.Single(await NotificationJobs.InAppAsync(App, id));
        Assert.Equal((fixture.Owner.User!.Id, "gate_required", $"/engine/{id}/runs/{runId}"), (required.UserId, required.Type, required.Link));
        var links = await NotificationScenario.LinksAsync(App, gateId);
        Assert.Equal(2, links.Count);
        var token = ApprovalTokens.Create(TevrinApiFactory.TestSigningKey, links.Single(l => l.Decision == ApprovalLinkDecision.Approve).Id);
        var view = await ProjectApi.ReadAsync<ApprovalLinkViewDto>(await fixture.Owner.Client.GetAsync(new Uri($"/api/approvals/{token}", UriKind.Relative), Ct));
        Assert.Equal(
            (gateId, id, CoachGates.PlanApproval, "Plan approval", (Guid?)runId, ProjectKind.Engine, $"/engine/{id}/runs/{runId}", ApprovalLinkStatus.Valid),
            (view.GateId, view.ProjectId, view.GateType, view.GateTitle, view.RunId, view.ProjectKind, view.PagePath, view.Status));
        Assert.Null(view.ArtifactSummary);
    }

    [Fact]
    public async Task FR611_An_engine_gate_s_link_decides_through_the_run_and_a_run_without_its_definition_is_DEFINITION_UNAVAILABLE()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(App, CoachPack.PackId);
        var id = fixture.Project.Id;
        var (runId, gateId) = await PendingGateAsync(id, DateTimeOffset.UtcNow, announce: true);
        await NotificationJobs.RunQueuedAsync(App, id);
        var hash = new string('e', 64);
        await ProjectApi.WithDbAsync(App, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({hash}, {CoachPack.PipelineId}, 0, {CoachPack.PackId}, CAST('{{}}' AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {hash} WHERE id = {runId}", Ct);
        });
        var links = await NotificationScenario.LinksAsync(App, gateId);
        var token = ApprovalTokens.Create(TevrinApiFactory.TestSigningKey, links.Single(l => l.Decision == ApprovalLinkDecision.Approve).Id);

        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/approvals/{token}", new { }, Ct), System.Net.HttpStatusCode.Conflict, ErrorCodes.DefinitionUnavailable);

        // Nothing changed: the gate is pending and both links are still unused (the decision rolled back with them).
        Assert.Equal(GateStatus.Pending, (await NotificationScenario.GateAsync(App, gateId)).Status);
        Assert.All(await NotificationScenario.LinksAsync(App, gateId), l => Assert.Null(l.UsedAt));
    }

    [Fact]
    public async Task FR613_An_app_s_gate_reminder_goes_to_the_app_s_owner()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(App, CoachPack.PackId);
        var id = fixture.Project.Id;
        var appOwner = await ApiSession.RegisterAsync(App);
        var appId = await ProjectApi.WithDbAsync(App, async db =>
        {
            var packId = await db.Packs.AsNoTracking().Where(p => p.Slug == CoachPack.PackId).Select(p => p.Id).FirstAsync(Ct);
            var app = new Tevrin.Domain.Entities.DeveloperApp
            {
                OwnerUserId = appOwner.User!.Id,
                Name = "Reminders",
                ClientId = $"app-{Guid.NewGuid():N}",
                Status = Tevrin.Domain.Entities.DeveloperAppStatus.Active,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.DeveloperApps.Add(app);
            db.AppWorkspaces.Add(new Tevrin.Domain.Entities.AppWorkspace { AppId = app.Id, PackId = packId, Subject = "u-1", ProjectId = id, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
            await db.Projects.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Kind, ProjectKind.App), Ct);
            return app.Id;
        });
        var (runId, gateId) = await PendingGateAsync(id, DateTimeOffset.UtcNow.AddHours(-25));

        await NotificationJobs.RunGateTimersAsync(App);
        await NotificationJobs.RunQueuedAsync(App, id);

        Assert.NotNull((await NotificationScenario.GateAsync(App, gateId)).RemindedAt);
        var reminder = Assert.Single(await NotificationJobs.InAppAsync(App, id));
        Assert.Equal((appOwner.User!.Id, "gate_reminder", $"/apps/{appId}/runs/{runId}"), (reminder.UserId, reminder.Type, reminder.Link));
    }

    /// <summary>
    /// An active coach run on the project with a pending <c>plan_approval</c> gate created at <paramref name="createdAt"/>;
    /// with <paramref name="announce"/>, the host's gate hook announces it in the same save, as the run driver does.
    /// </summary>
    private async Task<(Guid RunId, Guid GateId)> PendingGateAsync(Guid projectId, DateTimeOffset createdAt, bool announce = false)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var run = new PipelineRun
        {
            ProjectId = projectId,
            PipelineId = CoachPack.PipelineId,
            DefinitionHash = await ProjectApi.SdlcDefinitionHashAsync(App, db),
            CurrentStage = "plan",
            PackStatus = "awaiting_approval",
            Status = GenericRunStatus.Active,
            ApprovalMode = ApprovalMode.Strict,
            StartedAt = createdAt.AddMinutes(-5),
        };
        db.PipelineRuns.Add(run);
        var gate = new ApprovalGate
        {
            ProjectId = projectId,
            PipelineRunId = run.Id,
            Type = CoachGates.PlanApproval,
            CreatedAt = createdAt,
        };
        db.ApprovalGates.Add(gate);
        if (announce)
        {
            await scope.ServiceProvider.GetRequiredService<IGateNotifications>().OpenedAsync(run, gate, Ct);
        }

        await db.SaveChangesAsync(Ct);
        return (run.Id, gate.Id);
    }
}

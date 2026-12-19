using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.IntegrationTests.Notifications;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Gates;

/// <summary>
/// FR-611 (1.1.0): a Build project's gate is decided through the engine's gate routes, from the gate inbox, the run page or
/// an email link, with the same permissions, error codes and effects; <c>/api/projects/{id}/gates…</c> is gone.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class GateDecisionPathTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WebApplicationFactory<Program> App => NotificationTestApp.For(factory).Factory;

    [Fact]
    public async Task FR611_Approving_from_the_gate_inbox_the_run_page_and_an_email_link_gives_identical_outcomes()
    {
        using var viaInbox = await ProjectApi.FixtureAsync(App);
        using var viaRunPage = await ProjectApi.FixtureAsync(App);
        using var viaLink = await ProjectApi.FixtureAsync(App);
        var inboxGate = await PendingGateWithLinksAsync(viaInbox);
        var runPageGate = await PendingGateWithLinksAsync(viaRunPage);
        var linkGate = await PendingGateWithLinksAsync(viaLink);

        // The inbox: the Owner finds the gate in the shared inbox and decides it on the run the item names.
        var inbox = await ProjectApi.ReadAsync<PipelineGateInboxPageDto>(
            await viaInbox.Owner.Client.GetAsync(new Uri("/api/pipeline-gates?status=pending&gateType=spec_approval&limit=200", UriKind.Relative), Ct));
        var item = Assert.Single(inbox.Items, i => i.Gate.Id == inboxGate.Id);
        Assert.True(item.CanDecide);
        var fromInbox = await ProjectApi.ReadAsync<PipelineGateDto>(
            await viaInbox.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{item.Gate.RunId}/gates/{inboxGate.Id}/approve", new { comment = "Go" }, Ct));

        // The run page: the Owner opens the release version's run and decides the gate it lists.
        var runId = await RunRoutes.RunIdAsync(viaRunPage.Owner.Client, viaRunPage.Project.Id, viaRunPage.Project.ReleaseVersionId);
        var listed = Assert.Single(await ProjectApi.ReadAsync<List<PipelineGateDto>>(
            await viaRunPage.Owner.Client.GetAsync(new Uri($"/api/pipeline-runs/{runId}/gates?status=pending", UriKind.Relative), Ct)));
        Assert.Equal(runPageGate.Id, listed.Id);
        var fromRunPage = await ProjectApi.ReadAsync<PipelineGateDto>(
            await viaRunPage.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{listed.Id}/approve", new { comment = "Go" }, Ct));

        // The email link: the one-time approve link, confirmed by the Owner it was sent to.
        var fromLink = await ProjectApi.ReadAsync<PipelineGateDto>(
            await viaLink.Owner.Client.PostAsJsonAsync($"/api/approvals/{await ApproveTokenAsync(linkGate.Id)}", new { comment = "Go" }, Ct));

        PipelineGateDto[] decided = [fromInbox, fromRunPage, fromLink];
        ProjectFixture[] fixtures = [viaInbox, viaRunPage, viaLink];
        for (var i = 0; i < decided.Length; i++)
        {
            // The definition puts spec_approval on the stage whose entry it guards (planning), as plan_approval is execution's.
            Assert.Equal(
                (SdlcGates.SpecApproval, GateStatus.Approved, "Go", (Guid?)fixtures[i].Owner.User!.Id, fixtures[i].Owner.User!.Name, "planning"),
                (decided[i].Type, decided[i].Status, decided[i].Comment, decided[i].DecidedByUserId, decided[i].DecidedByName, decided[i].StageId));
            Assert.Equal(await RunRoutes.RunIdAsync(fixtures[i].Owner.Client, fixtures[i].Project.Id), decided[i].RunId);
        }

        var outcomes = new List<object>();
        foreach (var fixture in fixtures)
        {
            var id = fixture.Project.Id;
            var project = await LifecycleSeed.ProjectAsync(App, id);
            var transition = (await LifecycleSeed.TransitionsAsync(App, id))[^1];
            outcomes.Add(string.Join(
                " | ",
                $"{project.CurrentPhase} {project.Status} {project.Checkpoint}",
                $"{transition.FromPhase} {transition.ToPhase} {transition.Kind} {transition.Checkpoint} {transition.Reason}",
                string.Join(",", await EventTypesAsync(id)),
                string.Join(",", (await LifecycleSeed.JobsAsync(App, id)).Select(j => j.Type)),
                (await LifecycleSeed.NotificationJobsAsync(App, id)).Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        Assert.Equal(Phase.Planning, (await LifecycleSeed.ProjectAsync(App, viaInbox.Project.Id)).CurrentPhase);
        Assert.Equal(outcomes[0], outcomes[1]);
        Assert.Equal(outcomes[0], outcomes[2]);

        // Every path leaves the gate's other links unusable: GATE_NOT_PENDING (decided elsewhere) or LINK_USED (this link).
        foreach (var (fixture, gate) in new[] { (viaInbox, inboxGate), (viaRunPage, runPageGate) })
        {
            await Problems.AssertAsync(
                await fixture.Owner.Client.PostAsJsonAsync($"/api/approvals/{await ApproveTokenAsync(gate.Id)}", new { }, Ct), HttpStatusCode.Conflict, ErrorCodes.GateNotPending);
        }

        await Problems.AssertAsync(
            await viaLink.Owner.Client.PostAsJsonAsync($"/api/approvals/{await ApproveTokenAsync(linkGate.Id)}", new { }, Ct), HttpStatusCode.Conflict, ErrorCodes.LinkUsed);
    }

    [Fact]
    public async Task FR611_Every_path_has_the_same_permissions_and_error_codes()
    {
        using var fixture = await ProjectApi.FixtureAsync(App);
        var gate = await PendingGateWithLinksAsync(fixture);
        var runId = await RunRoutes.RunIdAsync(fixture.Owner.Client, fixture.Project.Id);
        var approve = $"/api/pipeline-runs/{runId}/gates/{gate.Id}/approve";
        var token = await ApproveTokenAsync(gate.Id);

        // Only an Owner decides: a Contributor and a Viewer are FORBIDDEN on the run route and on the link.
        await Problems.AssertAsync(await fixture.Contributor.Client.PostAsJsonAsync(approve, new { }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Viewer.Client.PostAsJsonAsync(approve, new { }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Contributor.Client.PostAsJsonAsync($"/api/approvals/{token}", new { }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);

        // Someone who can't see the project gets NOT_FOUND; signed out, UNAUTHENTICATED.
        await Problems.AssertAsync(await fixture.Outsider.Client.PostAsJsonAsync(approve, new { }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var anonymous = new ApiSession(App);
        await Problems.AssertAsync(await anonymous.Client.PostAsJsonAsync(approve, new { }, Ct), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");

        // A comment over the limit is VALIDATION, and a gate of another run is NOT_FOUND.
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(approve, new { comment = new string('x', DecidePipelineGateRequest.CommentMaxLength + 1) }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        using var other = await ProjectApi.FixtureAsync(App);
        var otherRun = await RunRoutes.RunIdAsync(other.Owner.Client, other.Project.Id);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{otherRun}/gates/{gate.Id}/approve", new { }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        Assert.Equal(GateStatus.Pending, (await NotificationScenario.GateAsync(App, gate.Id)).Status);
        Assert.Equal(Phase.Specification, (await LifecycleSeed.ProjectAsync(App, fixture.Project.Id)).CurrentPhase);
    }

    /// <summary>A pending spec_approval gate whose notification job ran, so its approve and reject links exist.</summary>
    private async Task<Tevrin.Api.Features.Gates.GateDto> PendingGateWithLinksAsync(ProjectFixture fixture)
    {
        var gate = await NotificationScenario.PendingSpecGateAsync(App, fixture);
        await NotificationJobs.RunQueuedAsync(App, fixture.Project.Id);
        Assert.Equal(2, (await NotificationScenario.LinksAsync(App, gate.Id)).Count);
        return gate;
    }

    private async Task<string> ApproveTokenAsync(Guid gateId) =>
        ApprovalTokens.Create(
            TevrinApiFactory.TestSigningKey,
            (await NotificationScenario.LinksAsync(App, gateId)).Single(l => l.Decision == ApprovalLinkDecision.Approve).Id);

    /// <summary>The project's event types, sorted (events written in one save share a timestamp).</summary>
    private Task<List<string>> EventTypesAsync(Guid projectId) =>
        ProjectApi.WithDbAsync(App, db => db.Events.AsNoTracking()
            .Where(e => e.ProjectId == projectId)
            .Select(e => e.Type)
            .OrderBy(t => t)
            .ToListAsync(Ct));
}

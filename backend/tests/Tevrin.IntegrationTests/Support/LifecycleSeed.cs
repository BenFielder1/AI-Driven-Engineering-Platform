using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Review;
using Tevrin.Domain.Sdlc;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// Seeds lifecycle state directly through the DbContext (the artifact, execution and review endpoints arrive in later
/// phases), and reads back what the lifecycle wrote.
/// </summary>
public static class LifecycleSeed
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> AdvanceAsync(HttpClient client, Guid projectId, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsJsonAsync($"/api/projects/{projectId}/phase/advance", new { reason }, Ct);
    }

    /// <summary>FR-611: decides a gate through its run's gate route (<see cref="RunRoutes.DecideAsync"/>); the response body is
    /// the run's gate DTO (<c>PipelineGateDto</c>).</summary>
    public static Task<HttpResponseMessage> DecideAsync(HttpClient client, Guid projectId, Guid gateId, string action, object? body = null) =>
        RunRoutes.DecideAsync(client, projectId, gateId, action, body);

    /// <summary>
    /// Puts the project at a phase/version/mode (status follows phase unless given). FR-258: <paramref name="maxBuildFixAttempts"/>
    /// defaults to 0 (the build check off, so execution goes straight to Review as in 0.6.0) for the flows written before
    /// 0.6.1 part 2; the build check tests pass a value.
    /// </summary>
    public static Task SetProjectAsync(
        WebApplicationFactory<Program> factory, Guid projectId, Phase phase, int version, ApprovalMode mode, ProjectStatus? status = null, int reviewCycle = 0, int maxBuildFixAttempts = 0)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return SetAsync();

        async Task SetAsync()
        {
            // FR-614: the state is the project's run's; the build-fix limit stays on the project.
            await BuildStateSeed.UpdateAsync(factory, projectId, (build, definition) =>
            {
                build.MoveTo(new LifecycleState(phase, status ?? SdlcStages.StatusFor(definition, phase), version), definition, DateTimeOffset.UtcNow);
                build.ApprovalMode = mode;
                build.ReviewCycle = reviewCycle;
            });
            await ProjectApi.WithDbAsync(factory, db => db.Projects.Where(p => p.Id == projectId).ExecuteUpdateAsync(
                s => s.SetProperty(p => p.MaxBuildFixAttempts, maxBuildFixAttempts), Ct));
        }
    }

    public static Task<Artifact> AddArtifactAsync(
        WebApplicationFactory<Program> factory,
        Guid projectId,
        string type,
        ArtifactStatus status = ArtifactStatus.Locked,
        int version = 1,
        int projectVersionAtCreation = 1,
        DateTimeOffset? createdAt = null,
        string? content = null,
        Guid? createdByUserId = null) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            // 0.6.1 seeded the ArtifactType member name (PascalCase); tests assert this content.
            content ??= $"# {KeyNames.ToPascalCase(type)} v{version}";
            var artifact = new Artifact
            {
                CreatedByUserId = createdByUserId,
                ParentVersion = version > 1 ? version - 1 : null,
                ProjectId = projectId,
                Type = type,
                Version = version,
                Content = content,
                ContentHash = ContentHash.Compute(content),
                Status = status,
                CheckpointAtCreation = projectVersionAtCreation,
                CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
            };
            db.Artifacts.Add(artifact);
            await db.SaveChangesAsync(Ct);
            return artifact;
        });

    public static Task<IReadOnlyList<ExecutionStep>> AddStepsAsync(
        WebApplicationFactory<Program> factory, Guid projectId, Guid planId, int count, StepStatus status = StepStatus.Pending) =>
        ProjectApi.WithDbAsync<IReadOnlyList<ExecutionStep>>(factory, async db =>
        {
            var steps = Enumerable.Range(1, count).Select(n => new ExecutionStep
            {
                ProjectId = projectId,
                PlanArtifactId = planId,
                StepNumber = n,
                Title = $"Step {n}",
                Task = "Do it",
                DeclaredFiles = [new DeclaredFile($"src/file{n}.cs", FileAction.Create)],
                Status = status,
            }).ToList();
            db.ExecutionSteps.AddRange(steps);
            await db.SaveChangesAsync(Ct);
            return steps;
        });

    public static Task PrepareWorkingCopyAsync(WebApplicationFactory<Program> factory, Guid projectId) =>
        ProjectApi.WithDbAsync(factory, db => db.ReleaseVersions.Where(v => v.ProjectId == projectId)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.BranchName, $"aide/test-{projectId:N}"), Ct));

    public static Task AddTransitionAsync(WebApplicationFactory<Program> factory, Guid projectId, Phase from, Phase to, int version, DateTimeOffset createdAt) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            db.StateTransitions.Add(new StateTransition
            {
                ProjectId = projectId,
                FromPhase = from,
                ToPhase = to,
                Actor = "seed",
                Reason = "seed",
                Checkpoint = version,
                CreatedAt = createdAt,
            });
            await db.SaveChangesAsync(Ct);
        });

    /// <summary>A review agent run and a compliance report for <paramref name="projectVersion"/>.</summary>
    public static Task<ComplianceReport> AddReportAsync(
        WebApplicationFactory<Program> factory,
        Guid projectId,
        int projectVersion,
        ReviewDecision decision,
        EscalationReason? reason = null,
        DateTimeOffset? createdAt = null) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var at = createdAt ?? DateTimeOffset.UtcNow;
            var run = new AgentRun
            {
                ProjectId = projectId,
                Agent = SdlcAgents.CodeReview,
                Stage = Phase.Review.ToWire(),
                Provider = LlmProvider.Fake,
                Model = "fake-1",
                PromptVersion = "code-review@1",
                Status = AgentRunStatus.Succeeded,
                CreatedAt = at,
            };
            var report = new ComplianceReport
            {
                ProjectId = projectId,
                ReviewCycle = 1,
                Checkpoint = projectVersion,
                Score = decision == ReviewDecision.ReleaseEligible ? 0.950m : 0.700m,
                DriftLevel = DriftLevel.Low,
                Decision = decision,
                EscalationReason = reason,
                AgentRunId = run.Id,
                CreatedAt = at,
            };
            db.AgentRuns.Add(run);
            db.ComplianceReports.Add(report);
            await db.SaveChangesAsync(Ct);
            return report;
        });

    public static Task<ApprovalGate> AddGateAsync(
        WebApplicationFactory<Program> factory, Guid projectId, string type, Guid? artifactId = null, DateTimeOffset? createdAt = null) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var gate = new ApprovalGate { ProjectId = projectId, Type = type, ArtifactId = artifactId, CreatedAt = createdAt ?? DateTimeOffset.UtcNow };
            db.ApprovalGates.Add(gate);
            await db.SaveChangesAsync(Ct);
            return gate;
        });

    /// <summary>The project row with its lifecycle state, read from its current run (FR-614).</summary>
    public static Task<ProjectView> ProjectAsync(WebApplicationFactory<Program> factory, Guid projectId) =>
        ProjectApi.WithDbAsync(factory, db => BuildStateSeed.ViewAsync(db, projectId));

    /// <summary>The project's jobs, oldest first, without <c>notification</c> jobs (FR-47 outbox; see <see cref="NotificationJobsAsync"/>).</summary>
    public static Task<List<Job>> JobsAsync(WebApplicationFactory<Program> factory, Guid projectId) =>
        ProjectApi.WithDbAsync(factory, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type != EngineJobTypes.Notification).OrderBy(j => j.CreatedAt).ToListAsync(Ct));

    /// <summary>The project's <c>notification</c> jobs (FR-47), oldest first.</summary>
    public static Task<List<Job>> NotificationJobsAsync(WebApplicationFactory<Program> factory, Guid projectId) =>
        ProjectApi.WithDbAsync(factory, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == EngineJobTypes.Notification).OrderBy(j => j.CreatedAt).ToListAsync(Ct));

    public static Task<List<AuditEvent>> EventsAsync(WebApplicationFactory<Program> factory, Guid projectId, string type) =>
        ProjectApi.WithDbAsync(factory, db => db.Events.AsNoTracking()
            .Where(e => e.ProjectId == projectId && e.Type == type).OrderBy(e => e.CreatedAt).ToListAsync(Ct));

    public static Task<List<StateTransition>> TransitionsAsync(WebApplicationFactory<Program> factory, Guid projectId) =>
        ProjectApi.WithDbAsync(factory, db => db.StateTransitions.AsNoTracking()
            .Where(t => t.ProjectId == projectId).OrderBy(t => t.CreatedAt).ToListAsync(Ct));

    public static Task<List<ApprovalGate>> GatesAsync(WebApplicationFactory<Program> factory, Guid projectId) =>
        ProjectApi.WithDbAsync(factory, db => db.ApprovalGates.AsNoTracking()
            .Where(g => g.ProjectId == projectId).OrderBy(g => g.CreatedAt).ToListAsync(Ct));

    public static JsonElement Payload(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Review;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure.Migrations;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>SPEC §5 data model against real PostgreSQL 18 with the migrations applied (CoreSchema).</summary>
[Collection(ApiTestGroup.Name)]
public sealed class CoreSchemaTests(TevrinApiFactory factory)
{
    private static readonly DateTimeOffset Now = new(2026, 10, 7, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DATA_core_schema_migration_is_applied_with_citext()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        // FR-577 (1.1.0): the CoreSchema migration is part of the baseline, which reuses the last 1.0.0 id.
        Assert.Contains(Baseline.MigrationId, await db.Database.GetAppliedMigrationsAsync(Ct));

        var citext = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_extension WHERE extname = 'citext'")
            .SingleAsync(Ct);
        Assert.Equal(1, citext);
    }

    [Fact]
    public async Task DATA_every_aggregate_round_trips()
    {
        var user = NewUser();
        var project = NewProject();
        var plan = NewArtifact(project.Id, SdlcArtifacts.ImplementationPlan, 1, user.Id);
        var run = new AgentRun
        {
            ProjectId = project.Id,
            Agent = SdlcAgents.PlanGenerator,
            Stage = Phase.Planning.ToWire(),
            Provider = LlmProvider.Openai,
            Model = "fake-model",
            PromptVersion = "plan-generator@1",
            InputArtifacts = [new InputArtifactRef(plan.Id, SdlcArtifacts.TechnicalSpecification, 2)],
            Output = """{"questions":["Who are the users?"]}""",
            Status = AgentRunStatus.Succeeded,
            Attempts = 1,
            InputTokens = 1200,
            OutputTokens = 800,
            CostEstimate = 0.0123m,
            DurationMs = 4567,
            CreatedAt = Now,
        };
        var step = new ExecutionStep
        {
            ProjectId = project.Id,
            PlanArtifactId = plan.Id,
            StepNumber = 2,
            Title = "Add API",
            Task = "Create the endpoints",
            DeclaredFiles = [new DeclaredFile("src/api.cs", FileAction.Create)],
            Dependencies = [1],
            Status = StepStatus.InProgress,
            Violations = [new GuardianViolation(GuardianCheck.FileLimit, "FILE_LIMIT", ViolationSeverity.Error, "Too many files")],
            FileManifest = [new FileManifestEntry("src/api.cs", FileAction.Create, new string('a', 64))],
        };
        var gate = new ApprovalGate
        {
            ProjectId = project.Id,
            Type = EngineGates.Escalation,
            ArtifactId = plan.Id,
            Status = GateStatus.Approved,
            Decision = EscalationDecision.Rollback,
            TargetCheckpoint = 2,
            ReviewerId = user.Id,
            CreatedAt = Now,
        };

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            db.Users.Add(user);
            db.Projects.Add(project);
            db.ProjectMembers.Add(new ProjectMembership { ProjectId = project.Id, UserId = user.Id, Role = ProjectRole.Owner, CreatedAt = Now });
            db.ProjectGitSettings.Add(new ProjectGitSettings { ProjectId = project.Id, Provider = GitProvider.GithubPat, RepoUrl = "https://github.com/x/y" });
            db.ProjectLlmSettings.Add(new ProjectLlmSettings
            {
                ProjectId = project.Id,
                Provider = LlmProvider.Anthropic,
                DefaultModel = "model-a",
                ModelsByAgent = new Dictionary<string, Tevrin.Engine.Domain.Agents.LlmChoice> { ["idea_refinement"] = new(LlmProvider.Anthropic, "model-b") },
            });
            db.ProjectNotificationSettings.Add(new ProjectNotificationSettings
            {
                ProjectId = project.Id,
                Channels = [new NotificationChannelConfig(Guid.CreateVersion7(), NotificationChannelType.Slack, "https://hooks.slack.test/x", null, ["gate_required"])],
            });
            db.ApiTokens.Add(new ApiToken { UserId = user.Id, Name = "cli", TokenHash = Hash(), CreatedAt = Now });
            db.Artifacts.Add(plan);
            db.AgentRuns.Add(run);
            db.ExecutionSteps.Add(step);
            db.ApprovalGates.Add(gate);
            db.ApprovalLinks.Add(new ApprovalLink { GateId = gate.Id, Decision = ApprovalLinkDecision.Approve, NonceHash = Hash(), ExpiresAt = Now.AddHours(72), CreatedAt = Now });
            db.StateTransitions.Add(new StateTransition { ProjectId = project.Id, FromPhase = null, ToPhase = Phase.Refinement, Actor = "aide-system", Reason = "created", Checkpoint = 1, CreatedAt = Now });
            db.ComplianceReports.Add(new ComplianceReport
            {
                ProjectId = project.Id,
                ReviewCycle = 1,
                Checkpoint = 5,
                Score = 0.825m,
                CategoryScores = [new CategoryScoreEntry(ReviewCategory.ApiContracts, 0.8m, 0.9m, 0.1m, [new ScoreEvidence("src/api.cs", "missing route")])],
                Violations =
                [
                    new ReviewFinding(ReviewCategory.Security, Severity.Critical, "Secret found", "src/x.cs"),
                    new ReviewFinding(ReviewCategory.DataModel, Severity.Minor, "Missing index", Source: FindingSource.Agent, Evidence: "orders.customer_id"),
                ],
                MissingFeatures = ["FR-9 settings"],
                Threshold = 0.85m,
                OptimizationPlanArtifactId = plan.Id,
                DriftLevel = DriftLevel.Low,
                DriftAreas = [new DriftAreaEntry("api", Severity.Minor, "Extra route")],
                Decision = ReviewDecision.ReviewRequired,
                AgentRunId = run.Id,
                CreatedAt = Now,
            });
            db.RollbackEvents.Add(new RollbackEvent
            {
                ProjectId = project.Id,
                FromCheckpoint = 3,
                TargetCheckpoint = 2,
                Reason = "bad plan",
                InvalidatedArtifactIds = [plan.Id],
                ResetStepIds = [step.Id],
                RequeuedStepIds = [plan.Id],
                RestoredPhase = Phase.Planning,
                TriggeredBy = user.Id.ToString(),
                CreatedAt = Now,
            });
            db.Releases.Add(new Release { ProjectId = project.Id, Checkpoint = 7, Tag = "v7-aide", Status = ReleaseStatus.Failed, ConflictingFiles = ["a.txt"], ErrorCode = "MERGE_CONFLICT", ErrorMessage = "conflict", Attempt = 2, CreatedAt = Now, CompletedAt = Now });
            db.Events.Add(new AuditEvent { ProjectId = project.Id, Type = "PHASE_CHANGED", Payload = """{"to":"planning"}""", Actor = "aide-system", CreatedAt = Now });
            db.Jobs.Add(new Job { ProjectId = project.Id, Type = "agent_run", Payload = """{"runId":"x"}""", RunAfter = Now, CreatedAt = Now });
            db.Notifications.Add(new Notification { UserId = user.Id, ProjectId = project.Id, Type = "gate_required", Title = "Gate", Body = "Approve", Link = "/projects/x", CreatedAt = Now });
            db.NotificationDeliveries.Add(new NotificationDelivery { ProjectId = project.Id, NotificationKey = $"gate_required:{gate.Id}", Channel = "slack", CreatedAt = Now });
            await db.SaveChangesAsync(Ct);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();

            var savedUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id, Ct);
            Assert.Equal(SystemRole.Admin, savedUser.SystemRole);

            var savedProject = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == project.Id, Ct);
            Assert.Equal(0.90m, savedProject.ComplianceThreshold);
            Assert.Equal(ApprovalMode.Advisory, savedProject.ApprovalMode);
            Assert.NotEqual(0u, savedProject.RowVersion);
            Assert.Equal(0, savedProject.ReviewCycle);
            Assert.Equal(0, savedProject.ExtraReviewCycles);

            var savedStep = await db.ExecutionSteps.AsNoTracking().SingleAsync(s => s.Id == step.Id, Ct);
            Assert.Equal(StepStatus.InProgress, savedStep.Status);
            Assert.Equal([1], savedStep.Dependencies);
            Assert.Equal(step.DeclaredFiles, savedStep.DeclaredFiles);
            Assert.Equal(step.Violations, savedStep.Violations);
            Assert.Equal(step.FileManifest, savedStep.FileManifest);

            var savedRun = await db.AgentRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct);
            Assert.Equal(0.0123m, savedRun.CostEstimate);
            Assert.Equal(run.InputArtifacts, savedRun.InputArtifacts);
            Assert.Equal(LlmProvider.Openai, savedRun.Provider);

            var savedGate = await db.ApprovalGates.AsNoTracking().SingleAsync(g => g.Id == gate.Id, Ct);
            Assert.Equal(EscalationDecision.Rollback, savedGate.Decision);
            Assert.Equal(2, savedGate.TargetCheckpoint);

            var report = await db.ComplianceReports.AsNoTracking().SingleAsync(r => r.ProjectId == project.Id, Ct);
            Assert.Equal(0.825m, report.Score);
            Assert.Equal(5, report.Checkpoint);
            var category = Assert.Single(report.CategoryScores);
            Assert.Equal(ReviewCategory.ApiContracts, category.Category);
            Assert.Equal((0.9m, 0.1m), (category.AgentScore, category.Penalty));
            Assert.Equal([new ScoreEvidence("src/api.cs", "missing route")], category.Evidence);
            Assert.Equal(Severity.Critical, report.Violations[0].Severity);
            Assert.Equal(FindingSource.Deterministic, report.Violations[0].Source);
            Assert.Equal((FindingSource.Agent, "orders.customer_id"), (report.Violations[1].Source, report.Violations[1].Evidence));
            Assert.Equal(0.85m, report.Threshold);
            Assert.Equal(plan.Id, report.OptimizationPlanArtifactId);
            Assert.Equal(["FR-9 settings"], report.MissingFeatures);

            var rollback = await db.RollbackEvents.AsNoTracking().SingleAsync(r => r.ProjectId == project.Id, Ct);
            Assert.Equal([plan.Id], rollback.InvalidatedArtifactIds);
            Assert.Equal([step.Id], rollback.ResetStepIds);
            Assert.Equal([plan.Id], rollback.RequeuedStepIds);
            Assert.Equal(Phase.Planning, rollback.RestoredPhase);
            Assert.Empty(rollback.CancelledGateIds);
            Assert.Empty(rollback.CancelledJobIds);

            var llm = await db.ProjectLlmSettings.AsNoTracking().SingleAsync(s => s.ProjectId == project.Id, Ct);
            Assert.Equal(new Tevrin.Engine.Domain.Agents.LlmChoice(LlmProvider.Anthropic, "model-b"), llm.ModelsByAgent["idea_refinement"]);
            var channels = await db.ProjectNotificationSettings.AsNoTracking().SingleAsync(s => s.ProjectId == project.Id, Ct);
            Assert.Equal(["gate_required"], Assert.Single(channels.Channels).Events);

            var release = await db.Releases.AsNoTracking().SingleAsync(r => r.ProjectId == project.Id, Ct);
            Assert.Equal(["a.txt"], release.ConflictingFiles);
            Assert.Equal(("MERGE_CONFLICT", "conflict", 2, (DateTimeOffset?)Now), (release.ErrorCode, release.ErrorMessage, release.Attempt, release.CompletedAt));
            Assert.Equal(JobStatus.Queued, (await db.Jobs.AsNoTracking().SingleAsync(j => j.ProjectId == project.Id, Ct)).Status);

            // Enums are stored as snake_case wire strings, also inside jsonb.
            var storedStatus = await db.Database
                .SqlQuery<string>($"SELECT status AS \"Value\" FROM execution_steps WHERE id = {step.Id}")
                .SingleAsync(Ct);
            Assert.Equal("in_progress", storedStatus);
            var storedCheck = await db.Database
                .SqlQuery<string>($"SELECT violations->0->>'check' AS \"Value\" FROM execution_steps WHERE id = {step.Id}")
                .SingleAsync(Ct);
            Assert.Equal("file_limit", storedCheck);
        }
    }

    [Fact]
    public async Task DATA_email_is_unique_case_insensitively()
    {
        var local = $"case-{Guid.NewGuid():N}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        db.Users.Add(NewUser($"{local}@Example.com"));
        await db.SaveChangesAsync(Ct);

        db.Users.Add(NewUser($"{local.ToUpperInvariant()}@example.COM"));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(ex.InnerException).SqlState);
    }

    [Fact]
    public async Task FR12_only_one_pending_gate_per_project_and_type()
    {
        var project = NewProject();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        db.Projects.Add(project);
        db.ApprovalGates.Add(new ApprovalGate { ProjectId = project.Id, Type = SdlcGates.SpecApproval, Status = GateStatus.Rejected, CreatedAt = Now });
        db.ApprovalGates.Add(new ApprovalGate { ProjectId = project.Id, Type = SdlcGates.SpecApproval, CreatedAt = Now });
        db.ApprovalGates.Add(new ApprovalGate { ProjectId = project.Id, Type = SdlcGates.PreRelease, CreatedAt = Now });
        await db.SaveChangesAsync(Ct);

        var duplicate = new ApprovalGate { ProjectId = project.Id, Type = SdlcGates.SpecApproval, CreatedAt = Now };
        db.ApprovalGates.Add(duplicate);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
        Assert.Equal("ux_approval_gates_project_id_type_pending", pg.ConstraintName);
    }

    [Fact]
    public async Task NFR_REL_only_one_active_execution_job_per_project()
    {
        var project = NewProject();
        var other = NewProject();
        var first = new Job { ProjectId = project.Id, Type = SdlcJobTypes.Execution, RunAfter = Now, CreatedAt = Now };
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        db.Projects.AddRange(project, other);
        db.Jobs.Add(first);
        db.Jobs.Add(new Job { ProjectId = project.Id, Type = "agent_run", RunAfter = Now, CreatedAt = Now });
        db.Jobs.Add(new Job { ProjectId = other.Id, Type = SdlcJobTypes.Execution, Status = JobStatus.Running, RunAfter = Now, CreatedAt = Now });
        await db.SaveChangesAsync(Ct);

        var duplicate = new Job { ProjectId = project.Id, Type = SdlcJobTypes.Execution, RunAfter = Now, CreatedAt = Now };
        db.Jobs.Add(duplicate);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
        Assert.Equal("ux_jobs_project_id_active_execution", pg.ConstraintName);

        db.Entry(duplicate).State = EntityState.Detached;
        first.Status = JobStatus.Succeeded;
        await db.SaveChangesAsync(Ct);

        db.Jobs.Add(new Job { ProjectId = project.Id, Type = SdlcJobTypes.Execution, RunAfter = Now, CreatedAt = Now });
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task FR11_stale_project_update_throws_concurrency_exception()
    {
        var project = NewProject();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            db.Projects.Add(project);
            await db.SaveChangesAsync(Ct);
        }

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var a = await dbA.Projects.SingleAsync(p => p.Id == project.Id, Ct);
        var b = await dbB.Projects.SingleAsync(p => p.Id == project.Id, Ct);

        a.CurrentPhase = Phase.Specification;
        a.Checkpoint = 2;
        await dbA.SaveChangesAsync(Ct);

        b.CurrentPhase = Phase.Specification;
        b.Checkpoint = 2;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => dbB.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task FR7_deleting_a_project_cascades_to_everything_it_owns()
    {
        var user = NewUser();
        var project = NewProject();
        var plan = NewArtifact(project.Id, SdlcArtifacts.ImplementationPlan, 1, user.Id);
        var run = new AgentRun { ProjectId = project.Id, Agent = SdlcAgents.CodeGenerator, Stage = Phase.Execution.ToWire(), Model = "m", PromptVersion = "1", CreatedAt = Now };
        var step = new ExecutionStep { ProjectId = project.Id, PlanArtifactId = plan.Id, StepNumber = 1, Title = "t", Task = "t" };
        var gate = new ApprovalGate { ProjectId = project.Id, Type = SdlcGates.PlanApproval, ArtifactId = plan.Id, CreatedAt = Now };

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            db.Users.Add(user);
            db.Projects.Add(project);
            db.ProjectMembers.Add(new ProjectMembership { ProjectId = project.Id, UserId = user.Id, Role = ProjectRole.Owner, CreatedAt = Now });
            db.ProjectGitSettings.Add(new ProjectGitSettings { ProjectId = project.Id });
            db.Artifacts.Add(plan);
            db.AgentRuns.Add(run);
            db.ExecutionSteps.Add(step);
            await db.SaveChangesAsync(Ct);

            run.StepId = step.Id;
            db.Artifacts.Add(NewArtifact(project.Id, SdlcArtifacts.TechnicalSpecification, 1, user.Id, run.Id));
            db.ApprovalGates.Add(gate);
            db.ApprovalLinks.Add(new ApprovalLink { GateId = gate.Id, NonceHash = Hash(), ExpiresAt = Now, CreatedAt = Now });
            db.ComplianceReports.Add(new ComplianceReport { ProjectId = project.Id, ReviewCycle = 1, AgentRunId = run.Id, CreatedAt = Now });
            db.StateTransitions.Add(new StateTransition { ProjectId = project.Id, ToPhase = Phase.Refinement, Actor = "a", Reason = "r", Checkpoint = 1, CreatedAt = Now });
            db.Events.Add(new AuditEvent { ProjectId = project.Id, Type = "PROJECT_CREATED", Actor = "a", CreatedAt = Now });
            db.Jobs.Add(new Job { ProjectId = project.Id, Type = "x", RunAfter = Now, CreatedAt = Now });
            db.Notifications.Add(new Notification { UserId = user.Id, ProjectId = project.Id, Type = "x", Title = "x", Body = "x", Link = "/", CreatedAt = Now });
            db.Releases.Add(new Release { ProjectId = project.Id, Checkpoint = 1, Tag = "v1-aide", Status = ReleaseStatus.Succeeded, CreatedAt = Now });
            await db.SaveChangesAsync(Ct);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            db.Projects.Remove(await db.Projects.SingleAsync(p => p.Id == project.Id, Ct));
            await db.SaveChangesAsync(Ct);

            Assert.False(await db.ProjectMembers.AnyAsync(m => m.ProjectId == project.Id, Ct));
            Assert.False(await db.ProjectGitSettings.AnyAsync(s => s.ProjectId == project.Id, Ct));
            Assert.False(await db.Artifacts.AnyAsync(a => a.ProjectId == project.Id, Ct));
            Assert.False(await db.AgentRuns.AnyAsync(r => r.ProjectId == project.Id, Ct));
            Assert.False(await db.ExecutionSteps.AnyAsync(s => s.ProjectId == project.Id, Ct));
            Assert.False(await db.ApprovalGates.AnyAsync(g => g.ProjectId == project.Id, Ct));
            Assert.False(await db.ApprovalLinks.AnyAsync(l => l.GateId == gate.Id, Ct));
            Assert.False(await db.ComplianceReports.AnyAsync(r => r.ProjectId == project.Id, Ct));
            Assert.False(await db.StateTransitions.AnyAsync(t => t.ProjectId == project.Id, Ct));
            Assert.False(await db.Events.AnyAsync(e => e.ProjectId == project.Id, Ct));
            Assert.False(await db.Jobs.AnyAsync(j => j.ProjectId == project.Id, Ct));
            Assert.False(await db.Notifications.AnyAsync(n => n.ProjectId == project.Id, Ct));
            Assert.False(await db.Releases.AnyAsync(r => r.ProjectId == project.Id, Ct));
            Assert.True(await db.Users.AnyAsync(u => u.Id == user.Id, Ct));
        }
    }

    private static AppUser NewUser(string? email = null)
    {
        email ??= $"user-{Guid.NewGuid():N}@example.com";
        return new AppUser
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            Name = "Test User",
            SystemRole = SystemRole.Admin,
            CreatedAt = Now,
        };
    }

    private static Project NewProject() => new()
    {
        Name = "Demo",
        Slug = $"demo-{Guid.NewGuid():N}",
        Idea = "An idea",
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private static Artifact NewArtifact(Guid projectId, string type, int version, Guid userId, Guid? runId = null) => new()
    {
        ProjectId = projectId,
        Type = type,
        Version = version,
        Content = "# Plan",
        ContentHash = Hash(),
        Status = ArtifactStatus.Locked,
        CheckpointAtCreation = 1,
        CreatedByUserId = userId,
        AgentRunId = runId,
        CreatedAt = Now,
    };

    private static string Hash() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
}

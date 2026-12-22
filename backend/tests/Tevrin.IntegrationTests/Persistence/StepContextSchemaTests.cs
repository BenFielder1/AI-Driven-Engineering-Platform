using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>FR-631, FR-632, FR-633, FR-635, §5 (M132StepContext, M133ParallelSteps): the step, project and agent run columns of
/// step packs, limits, continuations and declared plan fields, against real PostgreSQL.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class StepContextSchemaTests(TevrinApiFactory factory)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR632_FR635_step_context_round_trips()
    {
        var step = await AddStepAsync(s =>
        {
            s.Sections = ["Data model", "API"];
            s.Reads = ["src/app.cs"];
            s.Shared = ["migrations"];
            s.BaseCommit = new string('a', 40);
            s.CheckpointRef = $"refs/tevrin/steps/{s.Id}";
            s.HandOff = new string('x', 4000);
            s.Continuations = 2;
        });

        var stored = await ProjectApi.WithDbAsync(factory, db => db.ExecutionSteps.AsNoTracking().SingleAsync(s => s.Id == step.Id, Ct));

        Assert.Equal(["Data model", "API"], stored.Sections);
        Assert.Equal(["src/app.cs"], stored.Reads);
        Assert.Equal(["migrations"], stored.Shared);
        Assert.Equal((step.BaseCommit, step.CheckpointRef, step.HandOff, 2), (stored.BaseCommit, stored.CheckpointRef, stored.HandOff, stored.Continuations));
    }

    [Fact]
    public async Task FR635_a_step_written_without_the_new_columns_declares_nothing()
    {
        var step = await AddStepAsync(_ => { });
        var old = Guid.CreateVersion7();

        // The columns a 1.0.0 host names in its insert.
        var stored = await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO execution_steps (id, project_id, release_version_id, plan_artifact_id, step_number, title, task, declared_files,
                                             dependencies, covers, status, attempt, origin)
                SELECT {old}, project_id, release_version_id, plan_artifact_id, step_number + 1, title, task, declared_files,
                       dependencies, covers, status, attempt, origin
                FROM execution_steps WHERE id = {step.Id}
                """,
                Ct);
            return await db.ExecutionSteps.AsNoTracking().SingleAsync(s => s.Id == old, Ct);
        });

        Assert.Null(stored.Sections);
        Assert.Null(stored.Reads);
        Assert.Null(stored.Shared);
        Assert.Null(stored.BaseCommit);
        Assert.Null(stored.CheckpointRef);
        Assert.Null(stored.HandOff);
        Assert.Equal(0, stored.Continuations);
        Assert.Equal(0, stored.JoinFailures);
    }

    [Fact]
    public async Task FR635_not_declared_and_declared_as_none_stay_apart()
    {
        var undeclared = await AddStepAsync(_ => { });
        var none = await AddStepAsync(s => (s.Sections, s.Reads, s.Shared) = ([], [], []));

        await ProjectApi.WithDbAsync(factory, async db =>
        {
            Assert.True(await db.ExecutionSteps.AnyAsync(s => s.Id == undeclared.Id && s.Sections == null && s.Reads == null && s.Shared == null, Ct));
            var stored = await db.ExecutionSteps.SingleAsync(s => s.Id == none.Id, Ct);
            Assert.Equal((0, 0, 0), (stored.Sections?.Count, stored.Reads?.Count, stored.Shared?.Count));

            // A change between the two is seen and saved.
            stored.Reads = null;
            await db.SaveChangesAsync(Ct);
        });

        var changed = await ProjectApi.WithDbAsync(factory, db => db.ExecutionSteps.AsNoTracking().SingleAsync(s => s.Id == none.Id, Ct));
        Assert.Null(changed.Reads);
        Assert.NotNull(changed.Sections);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(ProjectDefaults.MaxStepToolCalls)]
    [InlineData(200)]
    public async Task FR631_max_step_tool_calls_accepts_40_to_200(int calls)
    {
        var project = NewProject();
        project.MaxStepToolCalls = calls;

        var stored = await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync(Ct);
            return await db.Projects.AsNoTracking().Where(p => p.Id == project.Id).Select(p => p.MaxStepToolCalls).SingleAsync(Ct);
        });

        Assert.Equal(calls, stored);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(39)]
    [InlineData(201)]
    public async Task FR631_max_step_tool_calls_outside_40_to_200_is_refused(int calls)
    {
        var project = NewProject();
        project.MaxStepToolCalls = calls;

        var ex = await ProjectApi.WithDbAsync(factory, db =>
        {
            db.Projects.Add(project);
            return Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        });

        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_projects_max_step_tool_calls"), (pg.SqlState, pg.ConstraintName));
    }

    [Fact]
    public async Task FR632_deleting_a_run_keeps_its_continuation_and_deleting_the_project_removes_both()
    {
        var project = NewProject();
        var first = NewRun(project.Id);
        var second = NewRun(project.Id);
        var third = NewRun(project.Id);
        second.ContinuationOf = first.Id;
        third.ContinuationOf = second.Id;

        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.Projects.Add(project);
            db.AgentRuns.AddRange(third, second, first);
            await db.SaveChangesAsync(Ct);
        });

        var links = await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.AgentRuns.Where(r => r.Id == first.Id).ExecuteDeleteAsync(Ct);
            return await db.AgentRuns.AsNoTracking().Where(r => r.ProjectId == project.Id).ToDictionaryAsync(r => r.Id, r => r.ContinuationOf, Ct);
        });

        Assert.Equal(2, links.Count);
        Assert.Null(links[second.Id]);
        Assert.Equal(second.Id, links[third.Id]);

        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Projects.Where(p => p.Id == project.Id).ExecuteDeleteAsync(Ct);
            Assert.False(await db.AgentRuns.AnyAsync(r => r.ProjectId == project.Id, Ct));
        });
    }

    private Task<ExecutionStep> AddStepAsync(Action<ExecutionStep> configure) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var project = NewProject();
            var plan = new Artifact
            {
                ProjectId = project.Id,
                Type = SdlcArtifacts.ImplementationPlan,
                Version = 1,
                Content = "# Plan",
                ContentHash = new string('b', 64),
                Status = ArtifactStatus.Locked,
                CheckpointAtCreation = 1,
                CreatedAt = Now,
            };
            var step = new ExecutionStep { ProjectId = project.Id, PlanArtifactId = plan.Id, StepNumber = 1, Title = "t", Task = "t" };
            configure(step);
            db.Projects.Add(project);
            db.Artifacts.Add(plan);
            db.ExecutionSteps.Add(step);
            await db.SaveChangesAsync(Ct);
            return step;
        });

    private static AgentRun NewRun(Guid projectId) => new()
    {
        ProjectId = projectId,
        Agent = SdlcAgents.CodeGenerator,
        Stage = Phase.Execution.ToWire(),
        Model = "m",
        PromptVersion = "1",
        CreatedAt = Now,
    };

    private static Project NewProject() => new()
    {
        Name = "Step context",
        Slug = $"step-context-{Guid.NewGuid():N}",
        Idea = "An idea",
        CreatedAt = Now,
        UpdatedAt = Now,
    };
}

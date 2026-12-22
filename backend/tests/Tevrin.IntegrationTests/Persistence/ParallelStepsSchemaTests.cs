using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>FR-635, FR-636, FR-637, §4.137, §5 (M133ParallelSteps): the parallel setting, join failures, the per-step index of
/// active execution jobs, and the migration both ways on a database in use, against real PostgreSQL.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class ParallelStepsSchemaTests(TevrinApiFactory factory)
{
    private const string ActiveExecutionIndex = "ux_jobs_project_id_active_execution";
    private const string Before = "20261222112235_M132StepContext";
    private const string After = "20261222171957_M133ParallelSteps";

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ProjectDefaults.MaxParallelSteps)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FR636_max_parallel_steps_accepts_1_to_3(int steps)
    {
        var project = NewProject();
        project.MaxParallelSteps = steps;

        var stored = await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync(Ct);
            return await db.Projects.AsNoTracking().Where(p => p.Id == project.Id).Select(p => p.MaxParallelSteps).SingleAsync(Ct);
        });

        Assert.Equal(steps, stored);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(4)]
    public async Task FR636_max_parallel_steps_outside_1_to_3_is_refused(int steps)
    {
        var project = NewProject();
        project.MaxParallelSteps = steps;

        await AssertRefusedAsync(PostgresErrorCodes.CheckViolation, "ck_projects_max_parallel_steps", db => db.Projects.Add(project));
    }

    [Fact]
    public async Task FR637_join_failures_count_from_0_and_are_never_negative()
    {
        var project = await AddProjectAsync();
        var plan = NewPlan(project.Id);
        var step = NewStep(project.Id, plan.Id, 1);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.Artifacts.Add(plan);
            db.ExecutionSteps.Add(step);
            await db.SaveChangesAsync(Ct);
            Assert.Equal(0, await db.ExecutionSteps.Where(s => s.Id == step.Id).Select(s => s.JoinFailures).SingleAsync(Ct));

            step.JoinFailures = 2;
            await db.SaveChangesAsync(Ct);
            Assert.Equal(2, await db.ExecutionSteps.Where(s => s.Id == step.Id).Select(s => s.JoinFailures).SingleAsync(Ct));
        });

        var negative = NewStep(project.Id, plan.Id, 2);
        negative.JoinFailures = -1;
        await AssertRefusedAsync(PostgresErrorCodes.CheckViolation, "ck_execution_steps_join_failures", db => db.ExecutionSteps.Add(negative));
    }

    [Fact]
    public async Task FR636_different_steps_of_a_project_have_active_execution_jobs_at_once()
    {
        var project = await AddProjectAsync();
        var step = Guid.CreateVersion7();

        await AddJobsAsync(
            NewJob(project.Id, step, JobStatus.Running),
            NewJob(project.Id, Guid.CreateVersion7(), JobStatus.Running),
            NewJob(project.Id, Guid.CreateVersion7()));

        await AssertSecondJobRefusedAsync(NewJob(project.Id, step));
    }

    [Fact]
    public async Task FR636_a_finished_job_of_a_step_does_not_block_the_next()
    {
        var project = await AddProjectAsync();
        var step = Guid.CreateVersion7();

        await AddJobsAsync(
            NewJob(project.Id, step, JobStatus.Succeeded),
            NewJob(project.Id, step, JobStatus.Dead),
            NewJob(project.Id, step, JobStatus.Cancelled),
            NewJob(project.Id, step));

        await AssertSecondJobRefusedAsync(NewJob(project.Id, step, JobStatus.Running));
    }

    [Fact]
    public async Task FR636_one_active_execution_job_per_project_when_no_step_is_named()
    {
        var project = await AddProjectAsync();
        var other = await AddProjectAsync();
        await AddJobsAsync(NewJob(project.Id, null, JobStatus.Running), NewJob(other.Id, null));

        await AssertSecondJobRefusedAsync(NewJob(project.Id, null));

        // The index alone doesn't stop a job with a step beside one without: the scheduler does.
        await AddJobsAsync(NewJob(project.Id, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task FR636_other_job_types_and_jobs_without_a_project_stay_outside_the_index()
    {
        var project = await AddProjectAsync();
        var step = Guid.CreateVersion7();

        // Rolled back, so no other test meets the jobs without a project: the rows only have to be accepted together.
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Jobs.AddRange(
                NewJob(project.Id, step, type: SdlcJobTypes.BuildFix),
                NewJob(project.Id, step, type: SdlcJobTypes.BuildFix),
                NewJob(null, null),
                NewJob(null, null));
            Assert.Equal(4, await db.SaveChangesAsync(Ct));
            await transaction.RollbackAsync(Ct);
        });
    }

    [Fact]
    public async Task FR636_a_job_may_outlive_its_step_and_goes_with_its_project()
    {
        var project = await AddProjectAsync();
        var plan = NewPlan(project.Id);
        var step = NewStep(project.Id, plan.Id, 1);
        var job = NewJob(project.Id, step.Id);

        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.Artifacts.Add(plan);
            db.ExecutionSteps.Add(step);
            db.Jobs.Add(job);
            await db.SaveChangesAsync(Ct);

            await db.ExecutionSteps.Where(s => s.Id == step.Id).ExecuteDeleteAsync(Ct);
            Assert.Equal(step.Id, await db.Jobs.Where(j => j.Id == job.Id).Select(j => j.StepId).SingleAsync(Ct));

            await db.Projects.Where(p => p.Id == project.Id).ExecuteDeleteAsync(Ct);
            Assert.False(await db.Jobs.AnyAsync(j => j.Id == job.Id, Ct));
        });
    }

    [Fact]
    public async Task FR635_FR636_FR637_the_migration_runs_both_ways_on_a_database_in_use()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync(Ct);
        await using var db = NewContext(connectionString);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);

        // A project with a running step and its running execution job, as an older host leaves them.
        var (project, plan, version, step) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO projects (id, name, slug, idea, compliance_threshold, max_files_per_step, max_review_cycles, tokens_used, execution_paused, created_at, updated_at)
            VALUES ({project}, 'In use', 'in-use', 'An idea', 0.90, 20, 3, 0, false, {Now}, {Now});
            INSERT INTO release_versions (id, project_id, version, request, status, created_at)
            VALUES ({version}, {project}, '0.1.0', 'r', 'in_development', {Now});
            """,
            Ct);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO artifacts (id, project_id, release_version_id, type, version, content, content_hash, status, checkpoint_at_creation, created_at)
            VALUES ({plan}, {project}, {version}, 'implementation_plan', 1, '# Plan', {new string('b', 64)}, 'locked', 1, {Now});
            INSERT INTO execution_steps (id, project_id, release_version_id, plan_artifact_id, step_number, title, task, declared_files, dependencies, status, attempt)
            VALUES ({step}, {project}, {version}, {plan}, 1, 't', 't', '[]', ARRAY[]::integer[], 'in_progress', 1);
            INSERT INTO jobs (id, type, payload, project_id, status, attempts, run_after, created_at)
            VALUES ({Guid.CreateVersion7()}, 'execution', jsonb_build_object(), {project}, 'running', 1, {Now}, {Now});
            """,
            Ct);
        var rowVersion = await ScalarAsync<string>(db, "SELECT xmin::text AS \"Value\" FROM execution_steps");

        await migrator.MigrateAsync(After, Ct);

        // The rows aren't rewritten, so a host that has the step loaded can still save it.
        Assert.Equal(rowVersion, await ScalarAsync<string>(db, "SELECT xmin::text AS \"Value\" FROM execution_steps"));
        Assert.Equal(1, await ScalarAsync<int>(db,
            "SELECT count(*)::int AS \"Value\" FROM execution_steps WHERE sections IS NULL AND reads IS NULL AND shared IS NULL AND join_failures = 0"));
        Assert.Equal(1, await ScalarAsync<int>(db, "SELECT max_parallel_steps AS \"Value\" FROM projects"));
        Assert.Equal(1, await ScalarAsync<int>(db, "SELECT count(*)::int AS \"Value\" FROM jobs WHERE status = 'running' AND step_id IS NULL"));

        // Two more steps' jobs are active and one field is declared when the migration is rolled back.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO jobs (id, type, payload, project_id, step_id, status, attempts, run_after, created_at)
            SELECT gen_random_uuid(), 'execution', jsonb_build_object(), {project}, gen_random_uuid(), 'queued', 0, {Now}, {Now} FROM generate_series(1, 2);
            UPDATE execution_steps SET sections = '["API"]';
            """,
            Ct);

        await migrator.MigrateAsync(Before, Ct);

        Assert.Equal(1, await ScalarAsync<int>(db, "SELECT count(*)::int AS \"Value\" FROM jobs WHERE status = 'running'"));
        Assert.Equal(2, await ScalarAsync<int>(db, "SELECT count(*)::int AS \"Value\" FROM jobs WHERE status = 'cancelled' AND completed_at IS NOT NULL"));
        Assert.Equal(1, await ScalarAsync<int>(db,
            "SELECT count(*)::int AS \"Value\" FROM execution_steps WHERE sections = '[\"API\"]' AND reads = '[]' AND shared = '[]'"));
        Assert.Equal(1, await ScalarAsync<int>(db,
            $"SELECT count(*)::int AS \"Value\" FROM pg_indexes WHERE indexname = '{ActiveExecutionIndex}' AND indexdef LIKE '%(project_id) WHERE%'"));
    }

    private Task AssertSecondJobRefusedAsync(Job job) =>
        AssertRefusedAsync(PostgresErrorCodes.UniqueViolation, ActiveExecutionIndex, db => db.Jobs.Add(job));

    private Task AssertRefusedAsync(string sqlState, string constraint, Action<TevrinDbContext> add) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            add(db);
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
            var pg = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal((sqlState, constraint), (pg.SqlState, pg.ConstraintName));
        });

    private Task AddJobsAsync(params Job[] jobs) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            db.Jobs.AddRange(jobs);
            await db.SaveChangesAsync(Ct);
        });

    private Task<Project> AddProjectAsync() =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var project = NewProject();
            db.Projects.Add(project);
            await db.SaveChangesAsync(Ct);
            return project;
        });

    private static Task<T> ScalarAsync<T>(TevrinDbContext db, string sql) => db.Database.SqlQueryRaw<T>(sql).SingleAsync(Ct);

    private static TevrinDbContext NewContext(string connectionString) =>
        new(new DbContextOptionsBuilder<TevrinDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable))
            .UseSnakeCaseNamingConvention()
            .Options);

    private static Job NewJob(Guid? projectId, Guid? stepId, JobStatus status = JobStatus.Queued, string type = SdlcJobTypes.Execution) => new()
    {
        ProjectId = projectId,
        StepId = stepId,
        Type = type,
        Status = status,
        RunAfter = Now,
        CreatedAt = Now,
    };

    private static Artifact NewPlan(Guid projectId) => new()
    {
        ProjectId = projectId,
        Type = SdlcArtifacts.ImplementationPlan,
        Version = 1,
        Content = "# Plan",
        ContentHash = new string('b', 64),
        Status = ArtifactStatus.Locked,
        CheckpointAtCreation = 1,
        CreatedAt = Now,
    };

    private static ExecutionStep NewStep(Guid projectId, Guid planId, int number) =>
        new() { ProjectId = projectId, PlanArtifactId = planId, StepNumber = number, Title = "t", Task = "t" };

    private static Project NewProject() => new()
    {
        Name = "Parallel steps",
        Slug = $"parallel-steps-{Guid.NewGuid():N}",
        Idea = "An idea",
        CreatedAt = Now,
        UpdatedAt = Now,
    };
}

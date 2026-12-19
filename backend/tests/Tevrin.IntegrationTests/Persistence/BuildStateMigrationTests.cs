using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure.Migrations;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>
/// FR-614, FR-615 (M128ProjectStateNullable): the migration copies the last project-row state onto each Build project's
/// current run (<see cref="M128ProjectStateNullable.CopyStateToRunsSql"/>), and the documented rollback script
/// (<c>deploy/scripts/rollback-1.1.0-state.sql</c>) copies the runs' state back onto the retired columns for the previous
/// release. Both run as the files hold them.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class BuildStateMigrationTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR614_M128_copies_the_project_rows_state_onto_its_current_run()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;

        // The row as the previous release left it: planning 3, strict, review cycle 2 with one extra cycle.
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE projects SET current_phase = 'planning', status = 'active', checkpoint = 3, approval_mode = 'strict', review_cycle = 2, extra_review_cycles = 1 WHERE id = {id}",
                Ct);
#pragma warning disable EF1002 // the migration's constant SQL, no user input
            await db.Database.ExecuteSqlRawAsync(M128ProjectStateNullable.CopyStateToRunsSql, Ct);
#pragma warning restore EF1002
        });

        var project = await LifecycleSeed.ProjectAsync(factory, id);
        Assert.Equal((Phase.Planning, ProjectStatus.Active, 3, ApprovalMode.Strict, 2, 1),
            (project.CurrentPhase, project.Status, project.Checkpoint, project.ApprovalMode, project.ReviewCycle, project.ExtraReviewCycles));
    }

    [Fact]
    public async Task FR615_the_roll_forward_script_copies_the_previous_releases_moves_back_onto_the_run()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        var script = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "deploy", "scripts", "rollforward-1.1.0-state.sql"), Ct);

        // The previous release, rolled back to, moved the project and granted an extra review cycle on the row only.
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE projects SET current_phase = 'review', status = 'reviewing', checkpoint = 5, approval_mode = 'advisory', review_cycle = 3, extra_review_cycles = 2 WHERE id = {id}",
                Ct);
#pragma warning disable EF1002 // the repository's roll-forward script, no user input
            await db.Database.ExecuteSqlRawAsync(script, Ct);
            await db.Database.ExecuteSqlRawAsync(script, Ct); // idempotent
#pragma warning restore EF1002
        });

        var project = await LifecycleSeed.ProjectAsync(factory, id);
        Assert.Equal((Phase.Review, ProjectStatus.Reviewing, 5, 3, 2),
            (project.CurrentPhase, project.Status, project.Checkpoint, project.ReviewCycle, project.ExtraReviewCycles));
    }

    [Fact]
    public async Task FR615_the_rollback_script_copies_the_moves_made_since_PR_4_back_onto_the_project_row()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ProjectRequest);
        var advanced = await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id);
        Assert.True(advanced.IsSuccessStatusCode);
        await BuildStateSeed.UpdateAsync(factory, id, (build, _) =>
        {
            build.ReviewCycle = 1;
            build.ExtraReviewCycles = 2;
            build.ApprovalMode = ApprovalMode.Autonomous;
        });

        var script = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "deploy", "scripts", "rollback-1.1.0-state.sql"), Ct);
        var rows = await ProjectApi.WithDbAsync(factory, async db =>
        {
#pragma warning disable EF1002 // the repository's rollback script, no user input
            await db.Database.ExecuteSqlRawAsync(script, Ct);
            await db.Database.ExecuteSqlRawAsync(script, Ct); // idempotent
#pragma warning restore EF1002
            return await db.Database.SqlQuery<Row>(
                    $"SELECT current_phase AS \"Phase\", status AS \"Status\", checkpoint AS \"Checkpoint\", approval_mode AS \"Mode\", review_cycle AS \"Cycle\", extra_review_cycles AS \"Extra\" FROM projects WHERE id = {id}")
                .SingleAsync(Ct);
        });

        Assert.Equal(new Row("specification", "active", 2, "autonomous", 1, 2), rows);
    }

    [Fact]
    public async Task FR615_the_rollback_script_gives_an_engine_project_the_previous_releases_defaults()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(factory, "coach");
        var id = fixture.Project.Id;
        var script = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "deploy", "scripts", "rollback-1.1.0-state.sql"), Ct);

        var rows = await ProjectApi.WithDbAsync(factory, async db =>
        {
#pragma warning disable EF1002 // the repository's rollback script, no user input
            await db.Database.ExecuteSqlRawAsync(script, Ct);
#pragma warning restore EF1002
            return await db.Database.SqlQuery<Row>(
                    $"SELECT current_phase AS \"Phase\", status AS \"Status\", checkpoint AS \"Checkpoint\", approval_mode AS \"Mode\", review_cycle AS \"Cycle\", extra_review_cycles AS \"Extra\" FROM projects WHERE id = {id}")
                .SingleAsync(Ct);
        });

        Assert.Equal(new Row("refinement", "active", 1, "advisory", 0, 0), rows);
        Assert.Null(await ProjectApi.WithDbAsync(factory, db => db.ReadStateAsync(id, Ct)));
    }

    /// <summary>The retired columns of one project row.</summary>
    private sealed record Row
    {
        public Row()
        {
        }

        public Row(string? phase, string? status, int? checkpoint, string? mode, int? cycle, int? extra) =>
            (Phase, Status, Checkpoint, Mode, Cycle, Extra) = (phase, status, checkpoint, mode, cycle, extra);

        public string? Phase { get; init; }

        public string? Status { get; init; }

        public int? Checkpoint { get; init; }

        public string? Mode { get; init; }

        public int? Cycle { get; init; }

        public int? Extra { get; init; }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "backend", "Tevrin.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("The repository root wasn't found.");
    }
}

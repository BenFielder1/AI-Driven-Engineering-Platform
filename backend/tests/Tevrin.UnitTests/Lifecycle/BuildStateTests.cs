using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Review;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;
using static Tevrin.UnitTests.Lifecycle.SdlcPipelineFixture;

namespace Tevrin.UnitTests.Lifecycle;

/// <summary>
/// FR-614, FR-294, D-0.7.0-28: a Build project's state is its run (<see cref="BuildState"/>), and transitions store their
/// generic kind.
/// </summary>
public class BuildStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Each SDLC move, applied on the engine: its stored generic kind and 0.6.1's <c>PHASE_CHANGED</c> kind.</summary>
    private static readonly (string Move, string Stored, string Event)[] Moves =
    [
        ("advance", "advance", "advance"),
        ("review cycle", "loop", "review_cycle"),
        ("rollback", "rollback", "rollback"),
        ("fallback", "fallback", "invalidation_fallback"),
        ("release no-op", "noop", "release_noop"),
        ("release completed", "status_change", "release_completed"),
        ("release awaiting merge", "status_change", "release_awaiting_merge"),
        ("release merge abandoned", "status_change", "release_merge_abandoned"),
        ("new version", "start", "new_version"),
    ];

    public static TheoryData<string, string, string> Kinds => [.. Moves];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FR294_each_transition_kind_is_stored_as_its_generic_kind(string move, string expected, string eventKind)
    {
        var all = new LifecycleSnapshot
        {
            Mode = ApprovalMode.Autonomous,
            TechnicalSpecificationLocked = true,
            ImplementationPlanLocked = true,
            CurrentPlanStepCount = 1,
            WorkingCopyPrepared = true,
            LatestReviewDecision = Domain.Review.ReviewDecision.ReviewRequired,
            LatestReviewProjectVersion = 4,
            OptimizationPlanLocked = true,
            OptimizationPlanStepCount = 1,
        };
        var review = new LifecycleState(Phase.Review, ProjectStatus.Reviewing, 4);
        var releasing = new LifecycleState(Phase.Release, ProjectStatus.Releasing, 4);
        var awaiting = releasing with { Status = ProjectStatus.AwaitingMerge };
        var applied = move switch
        {
            "advance" => Sdlc.Apply(review with { Phase = Phase.Planning, Status = ProjectStatus.Active }, SdlcTransitions.Advance(), all),
            "review cycle" => Sdlc.Apply(review, SdlcTransitions.ReviewCycle(), all),
            "rollback" => Sdlc.Apply(review, SdlcTransitions.Rollback(Phase.Planning, 2), all),
            "fallback" => Sdlc.Apply(review, SdlcTransitions.Fallback(Phase.Planning), all),
            "release no-op" => Sdlc.Apply(releasing, SdlcTransitions.ReleaseNoop(), all),
            "release completed" => Sdlc.Apply(releasing, SdlcTransitions.ReleaseCompleted(), all),
            "release awaiting merge" => Sdlc.Apply(releasing, SdlcTransitions.ReleaseAwaitingMerge(), all),
            "release merge abandoned" => Sdlc.Apply(awaiting, SdlcTransitions.ReleaseMergeAbandoned(), all),
            _ => Sdlc.NewVersion(releasing with { Status = ProjectStatus.Released }, LifecycleSnapshot.Empty),
        };

        Assert.True(applied.IsSuccess, applied.Error?.Message);
        Assert.Equal((expected, eventKind), (applied.Value.Kind, applied.Value.EventKind));
    }

    [Fact]
    public void FR294_every_engine_transition_kind_and_a_new_version_have_a_generic_kind() =>
        Assert.Equal(Enum.GetValues<RunTransitionKind>().Length + 1, Moves.Select(m => m.Stored).Distinct().Count());

    [Fact]
    public void FR614_a_move_writes_the_runs_stage_status_and_checkpoint_and_the_state_reads_them_back()
    {
        var build = new BuildState(new PipelineRun { StartedAt = Now, Iterations = new Dictionary<string, int>() });

        build.MoveTo(new LifecycleState(Phase.Review, ProjectStatus.Reviewing, 4), Definition, Now);
        build.ApprovalMode = ApprovalMode.Strict;
        build.ReviewCycle = 2;
        build.ExtraReviewCycles = 1;

        var run = build.Run;
        Assert.Equal(("review", "reviewing", GenericRunStatus.Active, 4, ApprovalMode.Strict, 1, (DateTimeOffset?)null),
            (run.CurrentStage, run.PackStatus, run.Status, run.Checkpoint, run.ApprovalMode, run.ExtraReviewCycles, run.CompletedAt));
        Assert.Equal(new Dictionary<string, int> { ["review"] = 2 }, run.Iterations);
        Assert.Equal((new LifecycleState(Phase.Review, ProjectStatus.Reviewing, 4), 2, 1, ApprovalMode.Strict),
            (build.Lifecycle, build.ReviewCycle, build.ExtraReviewCycles, build.ApprovalMode));
    }

    [Fact]
    public void FR614_clearing_the_review_state_resets_the_cycle_and_the_extra_cycles()
    {
        var build = new BuildState(new PipelineRun { Iterations = new Dictionary<string, int> { ["review"] = 3 }, ExtraReviewCycles = 2 });

        build.ClearReviewState();

        Assert.Equal((ReviewCycleRules.CycleAfterRollback, 0), (build.ReviewCycle, build.ExtraReviewCycles));
    }

    [Fact]
    public void FR614_setting_the_same_review_cycle_keeps_the_runs_loop_counters()
    {
        var iterations = new Dictionary<string, int> { ["review"] = 1 };
        var build = new BuildState(new PipelineRun { Iterations = iterations });

        build.ReviewCycle = 1;

        Assert.Same(iterations, build.Run.Iterations);
    }

    [Fact]
    public void FR614_a_released_project_completes_its_run_once_and_a_reopened_one_clears_the_end()
    {
        var build = new BuildState(new PipelineRun { StartedAt = Now, Iterations = new Dictionary<string, int>() });
        var released = new LifecycleState(Phase.Release, ProjectStatus.Released, 6);

        build.MoveTo(released, Definition, Now);
        build.MoveTo(released, Definition, Now.AddHours(1));
        Assert.Equal(("release", "released", GenericRunStatus.Completed, (DateTimeOffset?)Now),
            (build.Run.CurrentStage, build.Run.PackStatus, build.Run.Status, build.Run.CompletedAt));

        build.MoveTo(new LifecycleState(Phase.Review, ProjectStatus.Reviewing, 6), Definition, Now.AddHours(2));
        Assert.Equal((GenericRunStatus.Active, (DateTimeOffset?)null), (build.Run.Status, build.Run.CompletedAt));
    }

    [Theory]
    [InlineData(ProjectStatus.Active)]
    [InlineData(ProjectStatus.Building)]
    [InlineData(ProjectStatus.Reviewing)]
    [InlineData(ProjectStatus.Releasing)]
    [InlineData(ProjectStatus.RolledBack)]
    [InlineData(ProjectStatus.AwaitingMerge)]
    public void D_0_7_0_28_every_other_SDLC_status_is_stored_active(ProjectStatus status)
    {
        var build = new BuildState(new PipelineRun { Iterations = new Dictionary<string, int>() });

        build.MoveTo(new LifecycleState(Phase.Review, status, 4), Definition, Now);

        Assert.Equal((GenericRunStatus.Active, (DateTimeOffset?)null), (build.Run.Status, build.Run.CompletedAt));
    }

    [Fact]
    public void FR614_a_synchronous_save_that_adds_a_transition_is_not_supported()
    {
        var options = new DbContextOptionsBuilder<TevrinDbContext>()
            .UseNpgsql("Host=unused.invalid;Database=unused")
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new PipelineRunLinkInterceptor(TimeProvider.System))
            .Options;
        using var db = new TevrinDbContext(options);
        db.StateTransitions.Add(new StateTransition { ToPhase = Phase.Specification, Actor = "test", Checkpoint = 2 });

        Assert.Throws<NotSupportedException>(() => db.SaveChanges());
    }
}

using System.Text.Json;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>SPEC §6 (0.9.0): a failed stage's error (<c>CODE: detail</c>, the failed <c>stage.run</c> job's last error)
/// on its <c>stage_entered</c> timeline item, so the UI can show the stage error copy.</summary>
public class StageErrorTimelineTests
{
    private static readonly Guid RunId = Guid.CreateVersion7();

    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static TimelineItems.StageJobRow Job(Guid execution, JobStatus status, string? error, int minute, Guid? run = null) =>
        new(Guid.CreateVersion7(), JsonSerializer.Serialize(new StageRunPayload(run ?? RunId, execution), JsonSerializerOptions.Web), status, error, T0.AddMinutes(minute));

    [Fact]
    public void Section_6_a_failed_stage_run_job_gives_its_execution_the_code_and_detail()
    {
        var snapshot = Guid.CreateVersion7();
        var price = Guid.CreateVersion7();

        var errors = TimelineItems.StageErrors(RunId, [
            Job(snapshot, JobStatus.Failed, "MARKET_DATA_NOT_FOUND: Polymarket has no market 'x'.", 1),
            Job(price, JobStatus.Succeeded, null, 2),
        ]);

        Assert.Equal(new Dictionary<Guid, string> { [snapshot] = "MARKET_DATA_NOT_FOUND: Polymarket has no market 'x'." }, errors);
        var item = TimelineItems.Stage(new StageExecution { Id = snapshot, StageId = "snapshot" }, errors.GetValueOrDefault(snapshot));
        Assert.Equal((PipelineTimelineKind.StageEntered, "MARKET_DATA_NOT_FOUND: Polymarket has no market 'x'."), (item.Kind, item.Error));
        Assert.Null(TimelineItems.Stage(new StageExecution { Id = price, StageId = "price" }).Error);
    }

    [Fact]
    public void Section_6_the_newest_job_decides_so_a_retry_clears_the_error_and_a_dead_job_keeps_it()
    {
        var retried = Guid.CreateVersion7();
        var dead = Guid.CreateVersion7();
        var pending = Guid.CreateVersion7();

        var errors = TimelineItems.StageErrors(RunId, [
            Job(retried, JobStatus.Retried, "MARKET_DATA_UNAVAILABLE: timed out", 1),
            Job(retried, JobStatus.Succeeded, null, 2),
            Job(dead, JobStatus.Running, null, 1),
            Job(dead, JobStatus.Dead, "FANOUT_ISOLATION_BROKEN: branch saw a sibling", 3),
            Job(pending, JobStatus.Failed, "VALIDATION: bad", 1),
            Job(pending, JobStatus.Queued, null, 4),
        ]);

        Assert.Equal([dead], errors.Keys);
        Assert.Equal("FANOUT_ISOLATION_BROKEN: branch saw a sibling", errors[dead]);
    }

    [Fact]
    public void Section_6_other_runs_jobs_blank_errors_and_unreadable_payloads_are_ignored()
    {
        var execution = Guid.CreateVersion7();

        var errors = TimelineItems.StageErrors(RunId, [
            Job(execution, JobStatus.Failed, "VALIDATION: other run", 1, run: Guid.CreateVersion7()),
            Job(Guid.CreateVersion7(), JobStatus.Failed, "  ", 1),
            new TimelineItems.StageJobRow(Guid.CreateVersion7(), "not json", JobStatus.Failed, "VALIDATION: x", T0),
        ]);

        Assert.Empty(errors);
    }

    [Fact]
    public void Section_6_the_error_is_redacted_and_capped_like_agent_feedback()
    {
        var secret = "MARKET_DATA_UNAVAILABLE: failed with key sk-ant-api03-" + new string('a', 40);

        var shown = TimelineItems.Stage(new StageExecution { StageId = "snapshot" }, secret).Error!;

        Assert.StartsWith("MARKET_DATA_UNAVAILABLE: ", shown, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 40), shown, StringComparison.Ordinal);
        Assert.Equal(TimelineItems.MaxFeedbackLength + 1, TimelineItems.ErrorOf("VALIDATION: " + new string('x', 20_000))!.Length);
        Assert.Null(TimelineItems.ErrorOf(null));
    }
}

using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Agents;

namespace Tevrin.Engine.Tests.Agents;

/// <summary>
/// FR-377 (M75, amends FR-350): on each attempt the stage's <c>validate:</c> guards run first; a guard rejection rejects
/// the attempt with the guard's findings and the validator agents aren't called for it (no validator run is recorded).
/// The validator agents run only on an attempt every guard passed, and their findings join the same feedback. Here the
/// <c>fixture-review</c> check stage gains a <c>verifier</c> validator agent after its <c>fixture.report-consistent</c> guard.
/// </summary>
public class GuardBeforeValidatorTests
{
    private const string Volume = "weekly volume +25% > 10%";
    private const string Verifier = "verifier";
    private const string Inconsistent = $$"""{"consistent":false,"findings":["{{Volume}}"]}""";
    private const string Pass = """{ "verdict": "pass", "findings": [] }""";
    private const string Reject = """{ "verdict": "reject", "findings": [{ "reason": "The plan skips the taper.", "severity": "error" }] }""";

    /// <summary><c>fixture-review</c> whose check stage binds <see cref="Verifier"/> and lists it after the guard.</summary>
    private static string WithVerifier(string yaml)
    {
        const string Validate = "    validate:\n      - { guard: fixture.report-consistent }\n";
        Assert.Contains(Validate, yaml, StringComparison.Ordinal);
        return yaml.Replace(
            Validate,
            $"    agents:\n      - {{ key: {Verifier}, job_type: stage.run, prompt: fixture.check }}\n{Validate}      - {{ agent: {Verifier} }}\n",
            StringComparison.Ordinal);
    }

    private static List<AgentRun> VerifierRuns(AgentStageHarness harness) => [.. harness.Store.AgentRuns.Where(r => r.Agent == Verifier)];

    [Fact]
    public async Task FR377_a_guard_rejection_on_attempt_1_records_no_validator_run_and_attempt_2_runs_it()
    {
        var checker = new ScriptedResponder("checker", Inconsistent, AgentStageHarness.ValidReport);
        var verifier = new ScriptedResponder(Verifier, Pass);
        using var harness = new AgentStageHarness([checker, verifier], WithVerifier);

        var result = await harness.RunStageAsync("check");

        Assert.Equal(AgentStageEnd.Stored, result.End);
        Assert.Equal(2, result.Attempts.Count);
        var (first, second) = (result.Attempts[0].AgentRun, result.Attempts[1].AgentRun);

        // Attempt 1: the guard's finding is the feedback; the verifier wasn't called and has no run for that attempt.
        Assert.Equal(Volume, second.UserFeedback);
        Assert.Null(first.ValidatorFindings);
        Assert.DoesNotContain(harness.Store.AgentRuns, r => r.Id == AgentRunRules.RunId(first.Id, ValidatorAgentRules.RunKey(Verifier)));

        // Attempt 2 passed the guard, so the verifier ran once, for it.
        Assert.Single(verifier.Prompts);
        var run = Assert.Single(VerifierRuns(harness));
        Assert.Equal(AgentRunRules.RunId(second.Id, ValidatorAgentRules.RunKey(Verifier)), run.Id);
        Assert.Equal(second.Id, Assert.Single(harness.Store.Artifacts).AgentRunId);
    }

    /// <summary>§8 (0.9.0): each attempt's span counts its guard findings, and its validator findings only when the
    /// validator agents ran.</summary>
    [Fact]
    public async Task Section8_attempt_spans_count_guard_findings_and_validator_findings_where_validators_ran()
    {
        var stopped = new System.Collections.Concurrent.ConcurrentQueue<System.Diagnostics.Activity>();
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == Tevrin.Engine.Runtime.EngineTelemetry.SourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue,
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var checker = new ScriptedResponder("checker", Inconsistent, AgentStageHarness.ValidReport);
        var verifier = new ScriptedResponder(Verifier, """{ "verdict": "pass", "findings": [{ "reason": "Name the source.", "severity": "warning" }] }""");
        using var harness = new AgentStageHarness([checker, verifier], WithVerifier);

        Assert.Equal(AgentStageEnd.Stored, (await harness.RunStageAsync("check")).End);

        var attempts = stopped
            .Where(a => Equals(a.GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.PipelineRunIdTag), harness.Run.Id.ToString())
                && Equals(a.GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.AgentTag), "checker"))
            .OrderBy(a => a.GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.AttemptTag))
            .ToList();
        Assert.True(attempts.Count >= 2, $"{attempts.Count} checker spans");

        // Attempt 1: the guard found one problem, so the verifier didn't run (no validator tag).
        Assert.Equal(1, attempts[0].GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.GuardFindingsTag));
        Assert.Null(attempts[0].GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.ValidatorFindingsTag));

        // Attempt 2: the guard passed and the verifier's one (warning) finding is counted.
        Assert.Equal(0, attempts[1].GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.GuardFindingsTag));
        Assert.Equal(1, attempts[1].GetTagItem(Tevrin.Engine.Runtime.EngineTelemetry.ValidatorFindingsTag));
    }

    [Fact]
    public async Task FR377_validator_findings_join_the_feedback_when_every_guard_passes()
    {
        var checker = new ScriptedResponder("checker", AgentStageHarness.ValidReport, AgentStageHarness.ValidReport);
        var verifier = new ScriptedResponder(Verifier, Reject, Pass);
        using var harness = new AgentStageHarness([checker, verifier], WithVerifier);

        var result = await harness.RunStageAsync("check");

        Assert.Equal(AgentStageEnd.Stored, result.End);
        Assert.Equal(2, result.Attempts.Count);
        Assert.Equal(2, VerifierRuns(harness).Count);
        Assert.Contains("The plan skips the taper.", result.Attempts[1].AgentRun.UserFeedback, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR377_when_the_guard_rejects_every_attempt_the_validator_is_never_called()
    {
        var checker = new ScriptedResponder("checker", Inconsistent);
        var verifier = new ScriptedResponder(Verifier, Pass);
        using var harness = new AgentStageHarness([checker, verifier], WithVerifier);

        var result = await harness.RunStageAsync("check");

        Assert.Equal(AgentStageEnd.Escalated, result.End);
        Assert.Equal(Volume, result.Findings);
        Assert.Empty(verifier.Prompts);
        Assert.Empty(VerifierRuns(harness));
    }
}

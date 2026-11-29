using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>
/// D-0.9.0-9 (0.9.0): a rejected entry gate's comment becomes the feedback of the agent stage its <c>on_reject</c>
/// re-enters: labelled with the gate, secret-redacted, and nothing for an empty comment. Only entry gates count; fixture-cv's
/// <c>on_reject</c> sits on its external handler stage (an <c>external_action</c> gate decided mid-stage), so its tailor
/// gets no rejection feedback, as before.
/// </summary>
public class GateRejectionFeedbackTests
{
    private static readonly string Review = """
        pipeline: fixture-reject-feedback
        version: 1
        title: Reject feedback
        trigger: { kind: manual }
        approval_modes: [strict, advisory]
        default_approval_mode: advisory
        start: [draft]
        artifacts:
          draft: { title: Draft, format: markdown, approval: required, cascade: downstream }
        statuses:
          drafting: { generic: active }
          reviewing: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: drafting
            agent: { key: drafter, prompt: fixture.draft }
            output: draft
          - id: review
            title: Review
            status: reviewing
            gate: { type: draft_approval, modes: [strict, advisory], approves: draft }
            on_reject: { to: draft, max_iterations: 4 }
        """;

    private static PipelineDefinition Load(string yaml)
    {
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    [Fact]
    public void D_0_9_0_9_the_comment_is_labelled_with_the_gate_and_trimmed()
    {
        Assert.Equal(
            "The reviewer rejected the application_approval gate:\ndrop the Kotlin line",
            GateRejectionFeedback.Of("application_approval", "  drop the Kotlin line \n"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n")]
    public void D_0_9_0_9_an_empty_or_missing_comment_gives_no_feedback(string? comment)
    {
        Assert.Null(GateRejectionFeedback.Of("application_approval", comment));
    }

    [Fact]
    public void D_0_9_0_9_the_comment_is_secret_redacted_like_other_feedback()
    {
        var feedback = GateRejectionFeedback.Of("draft_approval", "Use key sk-ant-api03-AbC_123-xyz instead");

        Assert.Equal("The reviewer rejected the draft_approval gate:\nUse key [redacted] instead", feedback);
    }

    [Fact]
    public void D_0_9_0_9_only_entry_gates_whose_on_reject_targets_the_stage_reenter_it()
    {
        var definition = Load(Review);

        Assert.Equal(["draft_approval"], GateRejectionFeedback.GatesReentering(definition, "draft"));
        Assert.Empty(GateRejectionFeedback.GatesReentering(definition, "review"));

        // fixture-cv: on_reject on the external handler stage (no entry gate), so nothing re-enters tailor with feedback.
        Assert.Empty(GateRejectionFeedback.GatesReentering(Fixtures.Load("fixture-cv.pipeline.yaml"), "tailor"));
    }
}

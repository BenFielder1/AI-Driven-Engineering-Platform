using Tevrin.ConsumerApi.Runs;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.UnitTests.Consumer;

/// <summary>FR-493 (1.0.0, M103): an app's timeline never carries an agent's prompt, model, usage or tool request details.</summary>
public sealed class ConsumerTimelineTests
{
    private static PipelineTimelineItemDto AgentRun(string? error = null) => new()
    {
        Id = Guid.CreateVersion7(),
        At = DateTimeOffset.UnixEpoch,
        Kind = PipelineTimelineKind.AgentRun,
        StageId = "draft",
        AgentKey = "drafter",
        AgentRunStatus = AgentRunStatus.Succeeded,
        Model = "claude-sonnet",
        PromptVersion = "lookup.draft@3",
        InputTokens = 1200,
        OutputTokens = 300,
        Cost = 0.01m,
        DurationMs = 2_000,
        Feedback = "Earlier feedback",
        Input = "SYSTEM: secret prompt. Call https://api.acme.test/search?q=x",
        InputTruncated = false,
        Output = "{\"draft\":\"...\"}",
        OutputTruncated = false,
        ArtifactKey = "draft",
        ArtifactVersion = 1,
        AgentRunId = Guid.CreateVersion7(),
        Error = error,
    };

    [Fact]
    public void FR493_an_agent_run_keeps_status_timings_and_its_output_reference_only()
    {
        var item = AgentRun();
        var shown = ConsumerTimeline.Sanitise(item);

        Assert.Equal((item.AgentRunStatus, item.DurationMs, item.ArtifactKey, item.ArtifactVersion, item.AgentRunId),
            (shown.AgentRunStatus, shown.DurationMs, shown.ArtifactKey, shown.ArtifactVersion, shown.AgentRunId));
        Assert.Null(shown.Model);
        Assert.Null(shown.PromptVersion);
        Assert.Null(shown.InputTokens);
        Assert.Null(shown.OutputTokens);
        Assert.Null(shown.Cost);
        Assert.Null(shown.Feedback);
        Assert.Null(shown.Input);
        Assert.Null(shown.Output);
    }

    [Fact]
    public void FR493_an_agent_error_is_shown_only_as_its_code()
    {
        Assert.Equal("PROVIDER_ERROR", ConsumerTimeline.Sanitise(AgentRun("PROVIDER_ERROR")).Error);
        Assert.Equal("AGENT_FAILED", ConsumerTimeline.Sanitise(AgentRun("GET https://api.acme.test/search failed: 500")).Error);
    }

    [Fact]
    public void FR493_no_sanitised_entry_contains_prompt_text_or_a_tool_url()
    {
        var page = ConsumerTimeline.Sanitise(new PipelineTimelinePageDto([AgentRun(), AgentRun("tool https://api.acme.test failed")], null));
        var json = System.Text.Json.JsonSerializer.Serialize(page);

        Assert.DoesNotContain("secret prompt", json, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", json, StringComparison.Ordinal);
    }

    [Fact]
    public void FR493_a_failed_stage_shows_only_its_code_never_the_host_in_its_detail()
    {
        var stage = new PipelineTimelineItemDto
        {
            Id = Guid.CreateVersion7(),
            At = DateTimeOffset.UnixEpoch,
            Kind = PipelineTimelineKind.StageEntered,
            StageId = "fetch",
            Error = "HTTP_TOOL_FAILED: GET https://api.acme.test/search answered 500",
        };

        Assert.Equal("HTTP_TOOL_FAILED", ConsumerTimeline.Sanitise(stage).Error);
        Assert.Equal(PackContentRedaction.StageFailed, ConsumerTimeline.Sanitise(stage with { Error = "api.acme.test refused" }).Error);
    }

    [Fact]
    public void FR493_other_entries_are_the_engines()
    {
        var gate = new PipelineTimelineItemDto { Id = Guid.CreateVersion7(), At = DateTimeOffset.UnixEpoch, Kind = PipelineTimelineKind.GateDecided, Comment = "ok" };
        Assert.Same(gate, ConsumerTimeline.Sanitise(gate));
    }
}

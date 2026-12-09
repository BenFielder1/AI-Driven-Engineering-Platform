using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>FR-500, §8 (1.0.0, M103): a run's timeline and map items without the pack's content, for a caller who may not
/// read it (an app owner's workspace running someone else's pack).</summary>
public sealed class PackContentRedactionTests
{
    private static PipelineTimelineItemDto AgentRun(string? error = null) => new()
    {
        Id = Guid.CreateVersion7(),
        At = DateTimeOffset.UnixEpoch,
        Kind = PipelineTimelineKind.AgentRun,
        AgentKey = "drafter",
        AgentRunStatus = AgentRunStatus.Failed,
        Model = "fake-model",
        PromptVersion = "draft@1",
        Input = "SYSTEM: the publisher's prompt",
        InputTruncated = false,
        Output = "draft text",
        OutputTruncated = false,
        Error = error,
    };

    [Fact]
    public void FR500_an_agent_run_loses_its_input_and_output_and_keeps_its_usage()
    {
        var shown = PackContentRedaction.Item(AgentRun());

        Assert.Equal((null, null, null, null), (shown.Input, shown.InputTruncated, shown.Output, shown.OutputTruncated));
        Assert.Equal(("fake-model", "draft@1"), (shown.Model, shown.PromptVersion));
    }

    [Theory]
    [InlineData("PROVIDER_ERROR", "PROVIDER_ERROR")]
    [InlineData("HTTP_TOOL_FAILED: GET https://api.acme.test/x answered 500", "HTTP_TOOL_FAILED")]
    [InlineData("tool https://api.acme.test failed", PackContentRedaction.AgentFailed)]
    [InlineData(null, null)]
    public void FR500_an_agent_error_is_only_its_code(string? error, string? shown) =>
        Assert.Equal(shown, PackContentRedaction.Item(AgentRun(error)).Error);

    [Fact]
    public void FR500_a_stage_error_is_only_its_code()
    {
        var stage = new PipelineTimelineItemDto
        {
            Id = Guid.CreateVersion7(),
            At = DateTimeOffset.UnixEpoch,
            Kind = PipelineTimelineKind.StageEntered,
            Error = "MARKET_DATA_NOT_FOUND: https://data.acme.test/q?ticker=X",
        };

        Assert.Equal("MARKET_DATA_NOT_FOUND", PackContentRedaction.Item(stage).Error);
        Assert.Equal(PackContentRedaction.StageFailed, PackContentRedaction.Item(stage with { Error = "boom at data.acme.test" }).Error);
    }

    [Fact]
    public void FR500_a_map_items_error_is_only_its_code()
    {
        var item = new PipelineMapItemDto(Guid.CreateVersion7(), 0, MapItemStatus.Failed, DateTimeOffset.UnixEpoch, null, null, null, "lookup.acme.test timed out", null, null, null);
        var page = PackContentRedaction.MapItems(new PipelineMapItemPageDto(new PipelineMapProgressDto(item.ExecutionId, 1, 0, 1), [item], null));

        Assert.Equal(PackContentRedaction.ItemFailed, Assert.Single(page.Items).Error);
    }

    [Fact]
    public void FR500_other_entries_are_unchanged()
    {
        var gate = new PipelineTimelineItemDto { Id = Guid.CreateVersion7(), At = DateTimeOffset.UnixEpoch, Kind = PipelineTimelineKind.GateDecided, Comment = "ok" };
        Assert.Same(gate, PackContentRedaction.Item(gate));
    }
}

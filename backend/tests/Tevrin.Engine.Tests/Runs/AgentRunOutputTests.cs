using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>FR-612 (1.1.0), FR-23, FR-71: what the run's agent-run routes read from a stored agent run, and what a caller
/// who may not read the pack's content sees of it (FR-500).</summary>
public sealed class AgentRunOutputTests
{
    [Fact]
    public void FR612_an_output_envelope_gives_its_text_warnings_continuations_and_output_limit()
    {
        var read = AgentRunOutput.Read("""{"text":"## 1. Overview","warnings":["SUMMARY_WAIT_TIMEOUT",3],"continuations":1,"maxOutputTokens":128000}""");

        Assert.Equal(("## 1. Overview", 1, 128_000), (read.Text, read.Continuations, read.MaxOutputTokens));
        Assert.Equal(["SUMMARY_WAIT_TIMEOUT"], read.Warnings);
    }

    [Theory]
    [InlineData("plain text")]
    [InlineData("{not json")]
    [InlineData("""{"other":1}""")]
    [InlineData("""{"text":5}""")]
    public void FR612_an_output_that_isnt_an_envelope_is_the_text_itself(string stored)
    {
        var read = AgentRunOutput.Read(stored);

        Assert.Equal((stored, (int?)null, (int?)null), (read.Text, read.Continuations, read.MaxOutputTokens));
        Assert.Empty(read.Warnings);
    }

    [Fact]
    public void FR612_no_output_reads_as_none() =>
        Assert.Null(AgentRunOutput.Read(null).Text);

    [Theory]
    [InlineData("[]", 0)]
    [InlineData("[{\"tool\":\"read_file\"},{\"tool\":\"list_dir\"}]", 2)]
    [InlineData("{}", 0)]
    [InlineData("not json", 0)]
    [InlineData(null, 0)]
    public void FR612_FR71_the_tool_call_count_is_the_length_of_the_tool_call_array(string? json, int expected) =>
        Assert.Equal(expected, AgentRunOutput.ToolCallCount(json));

    [Fact]
    public void FR612_FR71_tool_calls_keep_entries_with_a_tool_and_skip_the_rest()
    {
        var calls = AgentRunOutput.ToolCalls("""[{"tool":"read_file","arguments":{"path":"a.md"},"bytes":12,"truncated":true},{"nope":1},{"tool":"list_dir","error":"denied"}]""");

        Assert.Equal(["read_file", "list_dir"], calls.Select(c => c.Tool));
        Assert.Equal((12, true, (string?)null), (calls[0].Bytes, calls[0].Truncated, calls[0].Error));
        Assert.Equal("a.md", calls[0].Arguments.GetProperty("path").GetString());
        Assert.Equal("denied", calls[1].Error);
        Assert.Empty(AgentRunOutput.ToolCalls("{}"));
        Assert.Empty(AgentRunOutput.ToolCalls(null));
    }

    [Fact]
    public void FR612_FR500_a_redacted_agent_run_keeps_its_usage_and_loses_its_content()
    {
        var detail = new PipelineAgentRunDetailDto(Run("HTTP_TOOL_FAILED: GET https://api.acme.test/x answered 500"), "the draft", true,
            AgentRunOutput.ToolCalls("""[{"tool":"read_file"}]"""), ["SOME_WARNING"], 1, 4096);

        var shown = PackContentRedaction.AgentRun(detail);

        Assert.Equal(((string?)null, false, 0), (shown.Output, shown.OutputTruncated, shown.ToolCalls.Count));
        Assert.Equal(((string?)null, "HTTP_TOOL_FAILED"), (shown.Run.UserFeedback, shown.Run.Error));
        Assert.Equal((120, 45, "fake-model"), (shown.Run.InputTokens, shown.Run.OutputTokens, shown.Run.Model));
        Assert.Equal(detail.Warnings, shown.Warnings);

        var page = PackContentRedaction.AgentRuns(new PipelineAgentRunPageDto([Run("a tool at https://api.acme.test failed")], 1, 20, 1));
        Assert.Equal(((string?)null, PackContentRedaction.AgentFailed), (page.Items[0].UserFeedback, page.Items[0].Error));
    }

    private static PipelineAgentRunDto Run(string? error) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), null, "drafter", "draft", null, LlmProvider.Fake, "fake-model", "draft@1",
        [new PipelineAgentRunInputDto("brief", 1)], "Answer: yes", AgentRunStatus.Failed, 1, 120, 45, 0m, 900, error,
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, "drafter", null, null, 1, null, null,
        new AgentRunUsageDto(120, 120, null, null, 45, 0m, null));
}

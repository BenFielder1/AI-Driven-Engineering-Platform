using System.Net;
using System.Text.Json;
using Tevrin.Api.Features.Runs;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Agents;

/// <summary>FR-604, FR-605 (1.1.0): an SDLC agent run's request layout and its stored usage and cost, on the engine runner.</summary>
public sealed partial class AgentRunnerTests
{
    [Fact]
    public async Task FR604_FR605_A_run_is_sent_with_cache_markers_and_stores_the_cache_split_and_the_section_4_134_cost()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        await SetLlmInDbAsync(fixture.Project.Id, LlmProvider.Anthropic, "claude-sonnet-5-5", apiKey: "sk-project-key");
        _anthropic.Enqueue(HttpStatusCode.OK, """{"content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn","usage":{"input_tokens":20000,"cache_read_input_tokens":400000,"cache_creation_input_tokens":100000,"output_tokens":5000}}""");

        var outcome = await RunAsync(app, Spec(fixture.Project.Id, NewJob(fixture.Project.Id)));

        // FR-604: the system text and the stable user message carry cache markers; the key is the project's and agent's.
        var body = JsonDocument.Parse(Assert.Single(_anthropic.Requests).Body).RootElement;
        Assert.Equal("ephemeral", Assert.Single(body.GetProperty("system").EnumerateArray()).GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("ephemeral", body.GetProperty("messages")[0].GetProperty("content")[0].GetProperty("cache_control").GetProperty("type").GetString());

        // FR-605: every input token is stored (and counted against the budget), with the cached and written parts and the cost.
        var run = await LoadRunAsync(outcome.RunId);
        Assert.Equal((520_000, (int?)400_000, (int?)100_000, 5_000, (decimal?)0.38m), (run.InputTokens, run.CachedInputTokens, run.CacheWriteTokens, run.OutputTokens, run.CostEstimate));
        Assert.Equal(525_000, await TokensUsedAsync(fixture.Project.Id));
        var dto = await ProjectApi.ReadAsync<AgentRunDetailDto>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/runs/{outcome.RunId}", UriKind.Relative), Ct));
        Assert.Equal(new Tevrin.Engine.Api.AgentRunUsageDto(520_000, 20_000, 400_000, 100_000, 5_000, 0.38m, 0.7692), dto.Usage);
        Assert.Equal(0.38m, dto.CostEstimate);
    }

    [Fact]
    public async Task FR605_A_run_on_an_unpriced_model_stores_an_unknown_cost_never_0()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        var model = $"claude-new-{Guid.NewGuid():N}"[..20];
        await SetLlmInDbAsync(fixture.Project.Id, LlmProvider.Anthropic, model, apiKey: "sk-project-key");
        _anthropic.Enqueue(HttpStatusCode.OK, "{\"id\":\"" + model + "\",\"type\":\"model\",\"max_tokens\":96000}"); // the output-limit lookup
        _anthropic.Enqueue(HttpStatusCode.OK, """{"content":[{"type":"text","text":"ok"}],"stop_reason":"end_turn","usage":{"input_tokens":1000,"cache_read_input_tokens":3000,"output_tokens":50}}""");

        var outcome = await RunAsync(app, Spec(fixture.Project.Id, NewJob(fixture.Project.Id)));

        var run = await LoadRunAsync(outcome.RunId);
        Assert.Equal((4_000, (int?)3_000, (decimal?)null), (run.InputTokens, run.CachedInputTokens, run.CostEstimate));
        var dto = await ProjectApi.ReadAsync<AgentRunDetailDto>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/runs/{outcome.RunId}", UriKind.Relative), Ct));
        Assert.Equal((0m, (decimal?)null, (int?)3_000, 0.75), (dto.CostEstimate, dto.Usage!.Cost, dto.Usage.CachedInputTokens, dto.Usage.CachedShare));

        var pipelineRun = await ProjectApi.ReadAsync<Tevrin.Engine.Api.PipelineRunDto>(await fixture.Owner.Client.GetAsync(new Uri($"/api/pipeline-runs/{run.PipelineRunId}", UriKind.Relative), Ct));
        Assert.Equal((1, 0m, 3_000L), (pipelineRun.CostUnknownRuns, pipelineRun.Cost, pipelineRun.CachedInputTokens));
    }
}

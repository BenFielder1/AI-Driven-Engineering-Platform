using System.Net;
using Tevrin.Api.Agents;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Agents;

/// <summary>
/// FR-23, FR-612 (1.1.0): a Build project's agent runs on its run, <c>GET /api/pipeline-runs/{runId}/agent-runs[/{agentRunId}]</c>
/// (1.0.0's <c>/api/projects/{id}/runs</c> is gone) — paged newest first, agent filter, member access, NOT_FOUND.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class RunEndpointsTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR23_FR612_Members_list_agent_runs_newest_first_with_paging_and_an_agent_filter()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var oldest = await AddRunAsync(fixture.Project.Id, SdlcAgents.IdeaRefinement, now.AddMinutes(-3));
        var middle = await AddRunAsync(fixture.Project.Id, SdlcAgents.SpecGenerator, now.AddMinutes(-2));
        var newest = await AddRunAsync(fixture.Project.Id, SdlcAgents.SpecGenerator, now.AddMinutes(-1), status: AgentRunStatus.Failed, error: "PROVIDER_ERROR: Ollama returned HTTP 503.");
        var runId = await RunRoutes.RunIdAsync(fixture.Viewer.Client, fixture.Project.Id);

        var all = await ProjectApi.ReadAsync<PipelineAgentRunPageDto>(await RunRoutes.AgentRunsAsync(fixture.Viewer.Client, fixture.Project.Id));
        Assert.Equal([newest.Id, middle.Id, oldest.Id], all.Items.Select(r => r.Id));
        Assert.Equal((1, 20, 3), (all.Page, all.Limit, all.Total));

        var page2 = await ProjectApi.ReadAsync<PipelineAgentRunPageDto>(await RunRoutes.AgentRunsAsync(fixture.Contributor.Client, fixture.Project.Id, "page=2&limit=2"));
        Assert.Equal([oldest.Id], page2.Items.Select(r => r.Id));
        Assert.Equal(3, page2.Total);

        var specs = await ProjectApi.ReadAsync<PipelineAgentRunPageDto>(await RunRoutes.AgentRunsAsync(fixture.Owner.Client, fixture.Project.Id, "agent=spec_generator"));
        Assert.Equal([newest.Id, middle.Id], specs.Items.Select(r => r.Id));

        var failed = specs.Items[0];
        Assert.Equal((runId, SdlcAgents.SpecGenerator, Phase.Specification.ToWire(), LlmProvider.Ollama, "qwen2.5-coder", "1"),
            (failed.RunId, failed.Agent, failed.StageId, failed.Provider, failed.Model, failed.PromptVersion));
        Assert.Equal((AgentRunStatus.Failed, 4, "PROVIDER_ERROR: Ollama returned HTTP 503."), (failed.Status, failed.Attempts, failed.Error));
        Assert.Equal([new PipelineAgentRunInputDto(SdlcArtifacts.ProjectRequest, 3)], failed.InputArtifacts);
        Assert.Equal((120, 45, 0.0012m, 900L), (failed.InputTokens, failed.OutputTokens, failed.CostEstimate, failed.DurationMs));
        Assert.Equal((120, 45), (failed.Usage.InputTokens, failed.Usage.OutputTokens));
        Assert.NotNull(failed.ReleaseVersionId);
    }

    [Fact]
    public async Task FR23_FR612_Agent_run_detail_includes_the_output_text()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var run = await AddRunAsync(fixture.Project.Id, SdlcAgents.SpecGenerator, DateTimeOffset.UtcNow, output: new RunOutput("## 1. Overview", "end_turn"));

        var detail = await ProjectApi.ReadAsync<PipelineAgentRunDetailDto>(await RunRoutes.AgentRunAsync(fixture.Viewer.Client, fixture.Project.Id, run.Id));

        Assert.Equal((run.Id, "## 1. Overview", false, "Answer: yes"), (detail.Run.Id, detail.Output, detail.OutputTruncated, detail.Run.UserFeedback));
    }

    [Fact]
    public async Task FR23_FR612_Long_output_is_truncated()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var run = await AddRunAsync(fixture.Project.Id, SdlcAgents.CodeGenerator, DateTimeOffset.UtcNow, output: new RunOutput(new string('x', PipelineAgentRunReader.MaxOutputLength + 10), "max_tokens"));

        var detail = await ProjectApi.ReadAsync<PipelineAgentRunDetailDto>(await RunRoutes.AgentRunAsync(fixture.Viewer.Client, fixture.Project.Id, run.Id));

        Assert.Equal((PipelineAgentRunReader.MaxOutputLength, true), (detail.Output!.Length, detail.OutputTruncated));
    }

    [Fact]
    public async Task FR23_FR612_Unknown_agent_runs_and_agent_runs_of_other_projects_are_NOT_FOUND()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        using var other = await ProjectApi.FixtureAsync(factory);
        var foreign = await AddRunAsync(other.Project.Id, SdlcAgents.SpecGenerator, DateTimeOffset.UtcNow);
        var runId = await RunRoutes.RunIdAsync(fixture.Owner.Client, fixture.Project.Id);

        await Problems.AssertAsync(await AgentRunAsync(fixture.Owner.Client, runId, foreign.Id), HttpStatusCode.NotFound, "NOT_FOUND");
        await Problems.AssertAsync(await AgentRunAsync(fixture.Owner.Client, runId, Guid.CreateVersion7()), HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [Fact]
    public async Task FR23_FR612_Outsiders_get_404_anonymous_callers_401_and_bad_filters_400()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var run = await AddRunAsync(fixture.Project.Id, SdlcAgents.SpecGenerator, DateTimeOffset.UtcNow);
        var runId = await RunRoutes.RunIdAsync(fixture.Owner.Client, fixture.Project.Id);

        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(Path(runId), Ct), HttpStatusCode.NotFound, "NOT_FOUND");
        await Problems.AssertAsync(await AgentRunAsync(fixture.Outsider.Client, runId, run.Id), HttpStatusCode.NotFound, "NOT_FOUND");
        using var anonymous = new ApiSession(factory);
        await Problems.AssertAsync(await anonymous.Client.GetAsync(Path(runId), Ct), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        await Problems.AssertAsync(await fixture.Owner.Client.GetAsync(Path(runId, "agent=Not%20An%20Agent"), Ct), HttpStatusCode.BadRequest, "VALIDATION");
        await Problems.AssertAsync(await fixture.Owner.Client.GetAsync(Path(runId, "limit=101"), Ct), HttpStatusCode.BadRequest, "VALIDATION");
        await Problems.AssertAsync(await fixture.Owner.Client.GetAsync(Path(runId, "page=0"), Ct), HttpStatusCode.BadRequest, "VALIDATION");
        // An agent key the run never ran is an empty page, not an error (the engine's agent keys are open-ended).
        Assert.Empty((await ProjectApi.ReadAsync<PipelineAgentRunPageDto>(await fixture.Owner.Client.GetAsync(Path(runId, "agent=nope"), Ct))).Items);
    }

    [Fact]
    public async Task FR612_An_agent_run_is_found_by_its_id_alone_with_its_pipeline_run()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        using var other = await ProjectApi.FixtureAsync(factory);
        var run = await AddRunAsync(fixture.Project.Id, SdlcAgents.SpecGenerator, DateTimeOffset.UtcNow, output: new RunOutput("## 1. Overview", "end_turn"));
        var runId = await RunRoutes.RunIdAsync(fixture.Viewer.Client, fixture.Project.Id);
        var byId = new Uri($"/api/agent-runs/{run.Id}", UriKind.Relative);

        var detail = await ProjectApi.ReadAsync<PipelineAgentRunDetailDto>(await fixture.Viewer.Client.GetAsync(byId, Ct));
        var viaRun = await ProjectApi.ReadAsync<PipelineAgentRunDetailDto>(await AgentRunAsync(fixture.Viewer.Client, runId, run.Id));

        Assert.Equal((run.Id, runId, "## 1. Overview"), (detail.Run.Id, detail.Run.RunId, detail.Output));
        // Records holding lists compare those by reference: compare the wire form.
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(viaRun, ApiSession.Json), System.Text.Json.JsonSerializer.Serialize(detail, ApiSession.Json));
        // Someone who can't see the project, another project's member, an unknown id and a signed-out caller learn nothing.
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(byId, Ct), HttpStatusCode.NotFound, "NOT_FOUND");
        await Problems.AssertAsync(await other.Owner.Client.GetAsync(byId, Ct), HttpStatusCode.NotFound, "NOT_FOUND");
        await Problems.AssertAsync(
            await fixture.Owner.Client.GetAsync(new Uri($"/api/agent-runs/{Guid.CreateVersion7()}", UriKind.Relative), Ct), HttpStatusCode.NotFound, "NOT_FOUND");
        using var anonymous = new ApiSession(factory);
        await Problems.AssertAsync(await anonymous.Client.GetAsync(byId, Ct), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    private static Uri Path(Guid runId, string? query = null) =>
        new($"/api/pipeline-runs/{runId}/agent-runs{(query is null ? string.Empty : "?" + query)}", UriKind.Relative);

    private static Task<HttpResponseMessage> AgentRunAsync(HttpClient client, Guid runId, Guid agentRunId) =>
        client.GetAsync(new Uri($"/api/pipeline-runs/{runId}/agent-runs/{agentRunId}", UriKind.Relative), Ct);

    private Task<AgentRun> AddRunAsync(
        Guid projectId,
        string agent,
        DateTimeOffset createdAt,
        AgentRunStatus status = AgentRunStatus.Succeeded,
        string? error = null,
        RunOutput? output = null) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var run = new AgentRun
            {
                ProjectId = projectId,
                Agent = agent,
                Stage = Phase.Specification.ToWire(),
                Provider = LlmProvider.Ollama,
                Model = "qwen2.5-coder",
                PromptVersion = "1",
                InputArtifacts = [new InputArtifactRef(Guid.CreateVersion7(), SdlcArtifacts.ProjectRequest, 3)],
                UserFeedback = "Answer: yes",
                Output = output is null ? null : TevrinJson.Serialize(output),
                Status = status,
                Attempts = 4,
                InputTokens = 120,
                OutputTokens = 45,
                CostEstimate = 0.0012m,
                DurationMs = 900,
                Error = error,
                CreatedAt = createdAt,
                CompletedAt = createdAt,
            };
            db.AgentRuns.Add(run);
            await db.SaveChangesAsync(Ct);
            return run;
        });
}

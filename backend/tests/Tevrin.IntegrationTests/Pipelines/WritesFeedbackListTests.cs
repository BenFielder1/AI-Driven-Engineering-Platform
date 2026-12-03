using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-397 (0.9.0, M78): the <c>lessons</c> test pack: a worker does a task, then a reviewer whose one output writes
/// feedback for two agents (<c>writes_feedback: [{ agent: worker, from: worker_lessons }, { agent: reviewer, from:
/// reviewer_lessons }]</c>).
/// </summary>
public sealed class FeedbackListFixturePack : IPipelinePack
{
    public const string PipelineId = "fixture-feedback-list";

    public const string Yaml = """
        pipeline: fixture-feedback-list
        version: 1
        title: Fixture feedback list
        trigger: { kind: manual }
        approval_modes: [strict, advisory, autonomous]
        default_approval_mode: advisory
        start: [work]

        artifacts:
          task:   { title: Task, format: markdown, approval: auto_lock, cascade: none, input: true }
          result: { title: Result, format: markdown, approval: auto_lock, cascade: none }
          review: { title: Review, format: markdown, approval: auto_lock, cascade: none }

        statuses:
          working:   { generic: active }
          reviewing: { generic: active }

        stages:
          - id: work
            title: Do the task
            status: working
            agent: { key: worker, prompt: lessons.work }
            inputs: [task]
            output: result
            requires:
              - { input: task }

          - id: review
            title: Review the result
            status: reviewing
            agent: { key: reviewer, prompt: lessons.review }
            inputs: [result]
            output: review
            writes_feedback:
              - { agent: worker, from: worker_lessons }
              - { agent: reviewer, from: reviewer_lessons }
        """;

    public string Id => "lessons";

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", Yaml);
        registry.AddPrompt("lessons.work", "---\nversion: lessons.work-1\n---\nYou do tasks.\n<!-- user -->\nTask: {{TASK}}\n");
        registry.AddPrompt("lessons.review", "---\nversion: lessons.review-1\n---\nYou review results.\n<!-- user -->\nResult: {{RESULT}}\n");
    }
}

/// <summary>FR-397: one <c>writes_feedback</c> list writes entries for several agents from one output.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class WritesFeedbackListTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, params IFakeAgentResponder[] responders) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddPipelinePack(new FeedbackListFixturePack());
            foreach (var responder in responders)
            {
                s.AddSingleton(responder);
            }
        }));

    [Fact]
    public async Task FR397_each_agent_in_the_list_gets_one_entry_per_string_of_its_field()
    {
        var reviewer = new ScriptedResponder(
            "reviewer", """{ "worker_lessons": ["Check the units.", "Name the source."], "reviewer_lessons": ["Read the whole result first."] }""");
        await using var app = App(factory, new RecordingResponder("worker", "Summary."), reviewer);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "lessons");
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = FeedbackListFixturePack.PipelineId, approvalMode = "advisory", inputs = new { task = "Summarise the report." } },
                Ct),
            HttpStatusCode.Created);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var written = await ProjectApi.WithDbAsync(app, db => db.AgentFeedback.AsNoTracking()
            .Where(f => f.ProjectId == fixture.Project.Id).OrderBy(f => f.CreatedAt).ToListAsync(Ct));
        Assert.Equal(
            [("worker", "Check the units."), ("worker", "Name the source."), ("reviewer", "Read the whole result first.")],
            written.Select(f => (f.AgentKey, f.Text)));
        Assert.All(written, f => Assert.Equal((AgentFeedbackSource.Stage, run.Id, FeedbackListFixturePack.PipelineId), (f.Source, f.RunId, f.PipelineId)));
        Assert.Equal(3, written.Select(f => f.Id).Distinct().Count());

        // The entries are written once the review completes, and the run completes as before.
        Assert.Equal(GenericRunStatus.Completed, (await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct))).Status);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-513 (1.0.0 M94): the engine tests' <c>fixture-rules</c> pack: its definition and five rule files, with the prompts and
/// job types its agents use. It registers no guard.
/// </summary>
public sealed class FixtureRulesPack : IPipelinePack
{
    public const string PipelineId = "fixture-rules";

    private static readonly string[] RuleKeys = ["citations", "notes-ready", "no-hype", "spread", "settled"];

    public string Id => PipelineId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", Read(PipelineId + ".pipeline.yaml"));
        foreach (var key in RuleKeys)
        {
            registry.AddRule(key + ".rule.yaml", Read(key + ".rule.yaml"));
        }

        registry.AddPrompt("rules.write", "---\nversion: rules.write-1\n---\nYou write scripts.\n<!-- user -->\nNotes:\n{{RESEARCH_NOTES}}\n");
        registry.AddPrompt("rules.forecast", "---\nversion: rules.forecast-1\n---\nYou forecast.\n<!-- user -->\nNotes:\n{{RESEARCH_NOTES}}\n");
        registry.AddPrompt("rules.aggregate", "---\nversion: rules.aggregate-1\n---\nYou combine forecasts.\n<!-- user -->\nForecasts:\n{{FORECAST_ALL}}\n");
        registry.AddPrompt("rules.debate", "---\nversion: rules.debate-1\n---\nYou debate the script.\n<!-- user -->\nScript: {{SCRIPT}}\nYou are the {{ROLE}}.\nSo far:\n{{TRANSCRIPT}}\n");
        foreach (var jobType in (string[])["rules.optimist", "rules.pessimist", "rules.host", "rules.guest"])
        {
            registry.AddJobType(jobType);
        }
    }

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", name));
}

/// <summary>
/// FR-513 (1.0.0 M94, §4.120) through the run driver on <c>fixture-rules</c>, on the Fake provider: a <c>requires</c> rule
/// blocks the script stage until the research notes have facts; a <c>veto</c> rule ends the run vetoed with its findings
/// attributed to its key; an <c>aggregate.disagreement</c> rule's findings are stored as the aggregate's warning; a
/// <c>conversation.stop</c> rule stops the debate on the turn it finds nothing; a rule the run's pack doesn't have is
/// <c>DEFINITION_UNAVAILABLE</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class RuleDriverTests(TevrinApiFactory factory)
{
    private const string Facts = """{ "facts": [{ "id": "f1", "claim": "Revenue grew 12% in 2025" }] }""";
    private const string NoFacts = """{ "facts": [] }""";
    private const string Script = """{ "lines": [{ "kind": "claim", "text": "Revenue grew 12% last year", "factIds": ["f1"] }] }""";
    private const string HypedScript = """{ "lines": [{ "kind": "claim", "text": "A game-changer: revenue grew 12%", "factIds": ["f1"] }] }""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, params IFakeAgentResponder[] responders) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddPipelinePack(new FixtureRulesPack());
            foreach (var responder in responders)
            {
                s.AddSingleton(responder);
            }
        }));

    /// <summary>Every agent of the fixture: the writer answers <paramref name="script"/>, the forecasters
    /// <paramref name="optimist"/> and <paramref name="pessimist"/>, the debaters <paramref name="host"/> and
    /// <paramref name="guest"/>.</summary>
    private static IFakeAgentResponder[] Agents(
        string script = Script, double optimist = 0.6, double pessimist = 0.5, string[]? host = null, string[]? guest = null) =>
        [
            new ScriptedResponder("writer", script),
            new ScriptedResponder("optimist", Probability(optimist)),
            new ScriptedResponder("pessimist", Probability(pessimist)),
            new ScriptedResponder("aggregator", """{ "p": 0.55 }"""),
            new TurnResponder("host", host ?? ["Agreed, it holds up."]),
            new TurnResponder("guest", guest ?? ["Agreed."]),
        ];

    private static string Probability(double p) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{ "p": {{p:0.00}} }""");

    private static async Task<Guid> StartAsync(ProjectFixture fixture, string notes)
    {
        using var document = JsonDocument.Parse(notes);
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = FixtureRulesPack.PipelineId, approvalMode = "advisory", inputs = new { research_notes = document.RootElement.Clone() } },
                Ct),
            HttpStatusCode.Created);
        return run.Id;
    }

    private static Task<PipelineRun> RunAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    private static Task<List<StageExecution>> ExecutionsAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId).OrderBy(e => e.EnteredAt).ThenBy(e => e.Branch).ToListAsync(Ct));

    private static Task<List<Job>> FailedDriverJobsAsync(WebApplicationFactory<Program> app, Guid projectId) =>
        ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == EngineJobTypes.StageRun && j.Status == JobStatus.Failed).ToListAsync(Ct));

    private static Task<List<AgentRun>> AgentRunsAsync(WebApplicationFactory<Program> app, Guid runId, string agent) =>
        ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking().Where(r => r.PipelineRunId == runId && r.Agent == agent).ToListAsync(Ct));

    [Fact]
    public async Task FR513_a_requires_rule_blocks_the_stage_with_its_findings_until_the_inputs_change()
    {
        await using var app = App(factory, Agents());
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureRulesPack.PipelineId);
        var runId = await StartAsync(fixture, NoFacts);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        // notes-ready finds the notes have no facts: the script stage can't run and the writer wasn't called.
        var failed = Assert.Single(await FailedDriverJobsAsync(app, fixture.Project.Id));
        Assert.StartsWith(EngineErrorCodes.PhasePreconditionFailed + ":", failed.LastError, StringComparison.Ordinal);
        Assert.Contains("R1: the research notes have no facts", failed.LastError, StringComparison.Ordinal);
        var blocked = await RunAsync(app, runId);
        Assert.Equal((GenericRunStatus.Active, "script"), (blocked.Status, blocked.CurrentStage));
        Assert.Empty(await AgentRunsAsync(app, runId, "writer"));

        // New notes with a fact (FR-335 queues the driver again): the rule finds nothing and the run goes on to the end.
        using var notes = JsonDocument.Parse(Facts);
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/inputs/research_notes", notes.RootElement, Ct), HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Single(await AgentRunsAsync(app, runId, "writer"));
        Assert.Equal(GenericRunStatus.Completed, (await RunAsync(app, runId)).Status);
    }

    [Fact]
    public async Task FR513_a_veto_rule_ends_the_run_vetoed_with_its_findings_attributed_to_the_rule_key()
    {
        await using var app = App(factory, Agents(script: HypedScript));
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureRulesPack.PipelineId);
        var runId = await StartAsync(fixture, Facts);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var run = await RunAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "script", "vetoed"), (run.Status, run.CurrentStage, run.Outcome));
        var script = Assert.Single(await ExecutionsAsync(app, runId));
        Assert.Equal(["no-hype: V1: line [0] says game-changer"], JsonSerializer.Deserialize<string[]>(script.VetoFindings!)!);
        Assert.Empty(await FailedDriverJobsAsync(app, fixture.Project.Id));
    }

    [Fact]
    public async Task FR513_a_disagreement_rule_stores_its_findings_as_the_aggregate_warning_and_the_run_goes_on()
    {
        await using var app = App(factory, Agents(optimist: 0.9, pessimist: 0.2));
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureRulesPack.PipelineId);
        var runId = await StartAsync(fixture, Facts);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Equal(GenericRunStatus.Completed, (await RunAsync(app, runId)).Status);
        var aggregate = (await ExecutionsAsync(app, runId)).Single(e => e.StageId == "aggregate");
        Assert.Equal(["spread: D1: the forecasts are 0.7 apart"], JsonSerializer.Deserialize<string[]>(aggregate.VetoFindings!)!);
        Assert.Empty(await FailedDriverJobsAsync(app, fixture.Project.Id));
    }

    [Fact]
    public async Task FR513_forecasts_that_agree_leave_the_aggregate_without_a_warning()
    {
        await using var app = App(factory, Agents(optimist: 0.6, pessimist: 0.5));
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureRulesPack.PipelineId);
        var runId = await StartAsync(fixture, Facts);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Null((await ExecutionsAsync(app, runId)).Single(e => e.StageId == "aggregate").VetoFindings);
    }

    [Fact]
    public async Task FR513_a_stop_rule_stops_the_conversation_on_the_turn_it_finds_nothing()
    {
        await using var app = App(factory, Agents(host: ["I doubt the 12%.", "Fine, agreed.", "unused"], guest: ["It's in the notes.", "unused"]));
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureRulesPack.PipelineId);
        var runId = await StartAsync(fixture, Facts);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Equal(GenericRunStatus.Completed, (await RunAsync(app, runId)).Status);
        var turns = await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking()
            .Where(r => r.PipelineRunId == runId && r.TurnIndex != null).OrderBy(r => r.TurnIndex).ToListAsync(Ct));
        Assert.Equal(["host", "guest", "host"], turns.Select(t => t.Agent));
        var transcript = await ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking().SingleAsync(a => a.PipelineRunId == runId && a.Type == "transcript", Ct));
        Assert.Contains("Fine, agreed.", transcript.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("unused", transcript.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR513_a_rule_the_run_pack_does_not_have_is_DEFINITION_UNAVAILABLE_at_run_time()
    {
        await using var app = App(factory, Agents());
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureRulesPack.PipelineId);
        var runId = await StartAsync(fixture, Facts);
        var run = await RunAsync(app, runId);

        await using var scope = app.Services.CreateAsyncScope();
        var checks = scope.ServiceProvider.GetRequiredService<RuleChecks>();

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => checks.BindAsync(run, "missing", Ct));
        Assert.Equal(EngineErrorCodes.DefinitionUnavailable, failed.ErrorCode);
        Assert.Equal("citations", (await checks.BindAsync(run, "citations", Ct)).Name);
    }
}

using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Agents;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-376 (M75): <c>from_runs: { …, with_outcomes: true }</c> on <c>fixture-trends</c>: the flag's syntax and hash, each
/// list item carrying its run's current declared outcomes (handlers in <see cref="RunsInputFact"/>, agents in
/// <c>{{SCORES_RUNS}}</c>), and superseded or free-form scores left out.
/// </summary>
public class RunsInputOutcomesTests
{
    private static readonly DateTimeOffset Now = new(2030, 12, 2, 6, 0, 0, TimeSpan.Zero);

    private const string FromRuns = "from_runs: { pipeline: fixture-qa, artifact: scores, window: 7d, status: completed }";

    private const string WithOutcomes = "from_runs: { pipeline: fixture-qa, artifact: scores, window: 7d, status: completed, with_outcomes: true }";

    private static string TrendsYaml => FlowFixturePack.Yaml(FlowFixturePack.Trends);

    private static string TrendsWithOutcomes => Edit(FromRuns, WithOutcomes, TrendsYaml);

    private static PipelineDefinition Parse(string yaml)
    {
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    private static string Hash(string yaml) => DefinitionHash.Compute(Parse(yaml));

    // ---- the definition ----

    [Fact]
    public void FR376_with_outcomes_parses_validates_and_is_hashed_only_when_true()
    {
        var input = Assert.Single(Parse(TrendsWithOutcomes).FindStage("report")!.FromRuns);

        Assert.True(input.WithOutcomes);
        Assert.False(Assert.Single(Parse(TrendsYaml).FindStage("report")!.FromRuns).WithOutcomes);
        Assert.Empty(Errors(TrendsWithOutcomes, FlowFixturePack.Catalog));

        var json = DefinitionHash.CanonicalJson(Parse(TrendsWithOutcomes));
        Assert.Contains("\"with_outcomes\":true", json, StringComparison.Ordinal);
        Assert.Equal(Hash(TrendsWithOutcomes), DefinitionHash.Compute(Parse(json)));
        Assert.NotEqual(Hash(TrendsYaml), Hash(TrendsWithOutcomes));

        // false is the default: left out of the canonical JSON, so the hash is the fixture's.
        var withFalse = Edit(FromRuns, FromRuns.Replace(" }", ", with_outcomes: false }", StringComparison.Ordinal), TrendsYaml);
        Assert.Equal(ScaleConstructDefinitionTests.TrendsHash, Hash(withFalse));
        Assert.DoesNotContain("with_outcomes", DefinitionHash.CanonicalJson(Parse(TrendsYaml)), StringComparison.Ordinal);
    }

    [Fact]
    public void FR376_with_outcomes_must_be_a_bool()
    {
        var errors = Errors(Edit(FromRuns, FromRuns.Replace(" }", ", with_outcomes: sometimes }", StringComparison.Ordinal), TrendsYaml), FlowFixturePack.Catalog);

        Assert.Contains((DefinitionErrorCodes.Parse, "stages[0].inputs[0].from_runs.with_outcomes"), errors);
    }

    // ---- the pure rules ----

    private static readonly Guid Current = Guid.CreateVersion7();

    private static RunsInputCandidate Candidate(TimeSpan ago, string content, params RunOutcome[] outcomes) =>
        new(Guid.CreateVersion7(), FlowFixturePack.Qa, GenericRunStatus.Completed, Now - ago - TimeSpan.FromHours(1), Now - ago, content) { Outcomes = outcomes };

    private static readonly RunOutcome Interview = new("interview", 1, 0.7, 0.09, new DateTimeOffset(2030, 11, 30, 9, 0, 0, TimeSpan.Zero));

    private static readonly RunOutcome Salary = new("salary", 52000, null, 52000, new DateTimeOffset(2030, 12, 1, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void FR376_each_item_carries_its_runs_outcomes_sorted_by_metric_only_with_the_flag()
    {
        RunsInputCandidate[] candidates = [Candidate(TimeSpan.FromDays(1), "a", Salary, Interview), Candidate(TimeSpan.FromDays(2), "b")];
        var input = Parse(TrendsWithOutcomes).FindStage("report")!.FromRuns[0];

        var with = RunsInputRules.Select(input, candidates, Current, Now);
        var without = RunsInputRules.Select(input with { WithOutcomes = false }, candidates, Current, Now);

        Assert.Equal([["interview", "salary"], []], with.Select(i => i.Outcomes!.Select(o => o.Metric).ToList()));
        Assert.Equal(Interview, with[0].Outcomes![0]);
        Assert.All(without, i => Assert.Null(i.Outcomes));
    }

    [Fact]
    public void FR376_the_agent_list_adds_an_outcomes_block_and_renders_as_before_without_the_flag()
    {
        AggregateItem[] plain = [new("2030-12-01T05:00:00Z", "a"), new("2030-11-30T05:00:00Z", "b")];
        AggregateItem[] scored = [plain[0] with { Outcomes = [Interview, Salary] }, plain[1] with { Outcomes = [] }];

        Assert.Equal(FanOutRules.RenderList(plain), RunsInputRules.RenderList(plain));
        Assert.Equal(
            "### 2030-12-01T05:00:00Z\na\nOutcomes:\n"
            + "- interview: value 1, prediction 0.7, score 0.09, observed 2030-11-30T09:00:00Z\n"
            + "- salary: value 52000, score 52000, observed 2030-12-01T09:00:00Z\n\n"
            + "### 2030-11-30T05:00:00Z\nb\nOutcomes: none recorded",
            RunsInputRules.RenderList(scored));
    }

    // ---- the runtime read ----

    private static OutcomeScore Score(PipelineRun run, string metric, double value, double? prediction, double score, bool declared = true, DateTimeOffset? superseded = null) => new()
    {
        PipelineRunId = run.Id,
        AgentRunId = Guid.CreateVersion7(),
        Metric = metric,
        Kind = prediction is null ? OutcomeScoreKind.Number : OutcomeScoreKind.ProbabilityBrier,
        Value = value,
        Prediction = prediction,
        Score = score,
        ObservedAt = Now.AddDays(-1),
        Source = "user:test",
        MetricDeclared = declared,
        SupersededAt = superseded,
    };

    [Fact]
    public async Task FR376_fixture_trends_with_outcomes_gives_each_list_item_its_runs_current_outcomes()
    {
        var store = new InMemoryAgentStageStore();
        var projectId = Guid.CreateVersion7();
        var trends = new PipelineRun { ProjectId = projectId, PipelineId = FlowFixturePack.Trends, Status = GenericRunStatus.Active };
        PipelineRun QaRun(TimeSpan ago, string score)
        {
            var run = new PipelineRun
            {
                ProjectId = projectId,
                PipelineId = FlowFixturePack.Qa,
                Status = GenericRunStatus.Completed,
                StartedAt = Now - ago - TimeSpan.FromHours(1),
                CompletedAt = Now - ago,
            };
            store.Runs.Add(run);
            store.Artifacts.Add(new Artifact
            {
                ProjectId = projectId,
                PipelineRunId = run.Id,
                Type = "scores",
                Version = 1,
                Content = score,
                ContentHash = ContentHash.Compute(score),
                Status = ArtifactStatus.Locked,
            });
            return run;
        }

        var scored = QaRun(TimeSpan.FromDays(1), "scored");
        QaRun(TimeSpan.FromDays(2), "unscored");
        store.OutcomeScores.Add(Score(scored, "interview", 0, 0.7, 0.49, superseded: Now.AddHours(-1)));
        store.OutcomeScores.Add(Score(scored, "interview", 1, 0.7, 0.09));
        store.OutcomeScores.Add(Score(scored, "won", 1, 0.4, 0.36, declared: false));
        var stage = Parse(TrendsWithOutcomes).FindStage("report")!;

        var facts = await RunsInputs.WithFactAsync(store, trends, stage, Now, FactBag.Empty, TestContext.Current.CancellationToken);

        var list = Assert.Single(facts.Get<RunsInputFact>()!.Lists);
        Assert.Equal(["scored", "unscored"], list.Items.Select(i => i.Content));
        var interview = Assert.Single(list.Items[0].Outcomes!);
        Assert.Equal(("interview", 1d, (double?)0.7, 0.09), (interview.Metric, interview.Value, interview.Prediction, interview.Score));
        Assert.Empty(list.Items[1].Outcomes!);
    }
}

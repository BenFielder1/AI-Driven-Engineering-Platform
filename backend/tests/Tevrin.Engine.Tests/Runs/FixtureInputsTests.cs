using System.Text.Json;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Engine.Tests.Agents;
using Tevrin.Engine.Tests.Pipelines;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>
/// FR-509 (M93b) end to end on the <c>fixture-inputs</c> engine fixture: each guard and handler the definition names gets
/// its declared inputs, resolved by <see cref="InputResolver"/> from the run's artifacts as the run driver resolves them
/// (<c>requires</c> before the stage, the handler, then the <c>veto</c> on its output), and reads nothing else. The driver
/// path itself is <c>DeclaredInputsTests</c> in the integration tests.
/// </summary>
public class FixtureInputsTests
{
    private static readonly DateTimeOffset Now = new(2030, 12, 2, 9, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryAgentStageStore _stages = new();
    private readonly PipelineDefinition _definition = Fixtures.Load(FixtureInputsPack.DefinitionName);

    private InputResolver Resolver => new(new InMemoryDeclaredInputsStore(_stages), new FixedClock(Now));

    private StageDefinition Screen => _definition.Stages[0];

    /// <summary>A run of the fixture with a locked posting, pinned to <paramref name="profile"/> (none: no pin).</summary>
    private PipelineRun Start(string? posting = """{ "title": "Barista" }""", string? profile = null)
    {
        Dictionary<string, PinnedArtifact> pins = new(StringComparer.Ordinal);
        var run = new PipelineRun
        {
            ProjectId = Guid.CreateVersion7(),
            PipelineId = FixtureInputsPack.PipelineId,
            DefinitionHash = DefinitionHash.Compute(_definition),
            CurrentStage = "screen",
            PackStatus = "screening",
            ApprovalMode = ApprovalMode.Advisory,
            StartedAt = Now.AddMinutes(-5),
            PinnedArtifacts = pins,
        };
        if (profile is not null)
        {
            var version = InputArtifacts.Project(run, "fixture_profile", 1, profile);
            _stages.Artifacts.Add(version);
            pins["fixture_profile"] = new PinnedArtifact(version.Id, version.Version);
        }

        if (posting is not null)
        {
            _stages.Artifacts.Add(InputArtifacts.Of(run, "posting", 1, posting));
        }

        _stages.Runs.Add(run);
        return run;
    }

    private async Task<FactBag> FactsAsync(PipelineRun run, StageDefinition stage, DeclaredInputs? inputs, StageOutputFact? output = null) =>
        await Resolver.WithInputsAsync(run, _definition, stage, inputs, output, FactBag.Empty, Ct);

    /// <summary>The <c>screen</c> stage as the driver runs it: the requires guard, the handler, then the veto.</summary>
    private async Task<(GuardResult Requires, string Screening, GuardResult Veto)> ScreenAsync(PipelineRun run)
    {
        var requirement = Assert.IsType<GuardRequirement>(Screen.Requires[1]);
        var requires = await new PostingTitledGuard().EvaluateAsync(
            new GuardContext(run.Id, run.ProjectId, Screen.Id, run.ApprovalMode, await FactsAsync(run, Screen, requirement.Inputs)), Ct);

        var handled = await new ScreenHandler().ExecuteAsync(
            new StageHandlerContext(run.Id, run.ProjectId, Screen.Id, await FactsAsync(run, Screen, Screen.HandlerInputs)), Ct);
        var screening = handled.Output!;

        var output = new StageOutputFact("screening", ArtifactFormat.Json, screening);
        var veto = await new ProfileVetoGuard().EvaluateAsync(
            new GuardContext(run.Id, run.ProjectId, Screen.Id, run.ApprovalMode, await FactsAsync(run, Screen, Screen.Veto[0].Inputs, output)), Ct);
        return (requires, screening, veto);
    }

    [Fact]
    public async Task FR509_fixture_the_handler_and_the_veto_receive_the_pinned_profile()
    {
        var run = Start(profile: """{ "name": "cafes", "excluded": ["Barista"] }""");
        _stages.Artifacts.Add(InputArtifacts.Project(run, "fixture_profile", 2, """{ "name": "locked after the start", "excluded": [] }"""));

        var (requires, screening, veto) = await ScreenAsync(run);

        Assert.True(requires.Ok);
        using var doc = JsonDocument.Parse(screening);
        Assert.Equal(("Barista", "cafes"), (doc.RootElement.GetProperty("title").GetString(), doc.RootElement.GetProperty("profile").GetString()));
        Assert.Equal((run.Id.ToString(), "2030-12-02T09:30:00Z"), (doc.RootElement.GetProperty("run").GetString(), doc.RootElement.GetProperty("at").GetString()));
        Assert.Equal(["'Barista' is excluded by the profile"], veto.Reasons);
    }

    [Fact]
    public async Task FR509_fixture_with_no_pinned_profile_the_optional_input_is_null_and_nothing_is_vetoed()
    {
        var run = Start(profile: null);

        var (requires, screening, veto) = await ScreenAsync(run);

        Assert.True(requires.Ok);
        using var doc = JsonDocument.Parse(screening);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("profile").ValueKind);
        Assert.True(veto.Ok);
    }

    [Fact]
    public async Task FR509_fixture_a_missing_required_posting_fails_the_stage_with_SOURCE_ARTIFACT_MISSING()
    {
        var run = Start(posting: null);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => ScreenAsync(run));

        Assert.Equal(EngineErrorCodes.SourceArtifactMissing, failed.ErrorCode);
        Assert.False(failed.Transient);
        Assert.Contains("'posting' (posting)", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR509_fixture_the_requires_guard_reads_only_its_declared_posting()
    {
        var run = Start(posting: """{ "title": "" }""");
        var requirement = Assert.IsType<GuardRequirement>(Screen.Requires[1]);

        var facts = await FactsAsync(run, Screen, requirement.Inputs);
        var result = await new PostingTitledGuard().EvaluateAsync(new GuardContext(run.Id, run.ProjectId, Screen.Id, run.ApprovalMode, facts), Ct);

        Assert.Equal(["posting"], facts.Get<DeclaredInputsFact>()!.Values.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["the posting has no title"], result.Reasons);
    }

    [Fact]
    public async Task FR509_fixture_the_screen_handler_gets_earlier_runs_and_the_runs_scores()
    {
        var run = Start();
        var earlier = new PipelineRun
        {
            ProjectId = run.ProjectId,
            PipelineId = FixtureInputsPack.PipelineId,
            DefinitionHash = run.DefinitionHash,
            CurrentStage = "summarise",
            PackStatus = "completed",
            Status = GenericRunStatus.Completed,
            StartedAt = Now.AddDays(-3),
            CompletedAt = Now.AddDays(-3).AddHours(1),
        };
        _stages.Runs.Add(earlier);
        _stages.Artifacts.Add(InputArtifacts.Of(earlier, "screening", 1, """{ "title": "Chef" }"""));
        _stages.OutcomeScores.Add(new OutcomeScore { PipelineRunId = run.Id, Metric = "fit", Value = 1, Score = 1, MetricDeclared = true });

        var (_, screening, _) = await ScreenAsync(run);

        using var doc = JsonDocument.Parse(screening);
        Assert.Equal((1, 1), (doc.RootElement.GetProperty("earlier").GetInt32(), doc.RootElement.GetProperty("scores").GetInt32()));
    }

    [Fact]
    public async Task FR509_fixture_summarise_reads_every_screening_version_and_the_current_ones_warnings()
    {
        var run = Start();
        var agentRun = new AgentRun
        {
            PipelineRunId = run.Id,
            ValidatorFindings = """[{ "agent": "checker", "reason": "Vague title.", "severity": "warning" }]""",
        };
        _stages.AgentRuns.Add(agentRun);
        _stages.Artifacts.Add(InputArtifacts.Of(run, "screening", 1, """{ "title": "Barista" }""", ArtifactStatus.Superseded));
        var second = InputArtifacts.Of(run, "screening", 2, """{ "title": "Barista II" }""");
        _stages.Artifacts.Add(new Artifact
        {
            ProjectId = second.ProjectId,
            PipelineRunId = run.Id,
            Type = "screening",
            Version = 2,
            Content = second.Content,
            ContentHash = second.ContentHash,
            Status = ArtifactStatus.Locked,
            AgentRunId = agentRun.Id,
        });
        var summarise = _definition.Stages[1];

        var handled = await new SummariseHandler().ExecuteAsync(
            new StageHandlerContext(run.Id, run.ProjectId, summarise.Id, await FactsAsync(run, summarise, summarise.HandlerInputs)), Ct);

        Assert.Equal("2 screenings, 1 warnings", handled.Output);
    }
}

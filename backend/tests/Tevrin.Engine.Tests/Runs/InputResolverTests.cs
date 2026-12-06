using System.Text.Json;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Engine.Tests.Agents;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>
/// FR-509 (M93b): <see cref="InputResolver"/> resolves each input kind of §4.120 into one JSON object, with "current"
/// meaning what the host inputs sources mean, a missing optional input <c>null</c> and a missing required one
/// <c>SOURCE_ARTIFACT_MISSING</c>.
/// </summary>
public class InputResolverTests
{
    private static readonly DateTimeOffset Now = new(2030, 12, 2, 9, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryAgentStageStore _stages = new();
    private readonly PipelineDefinition _definition = Load("""
        pipeline: inputs-probe
        version: 1
        title: Inputs probe
        start: [work]
        artifacts:
          profile: { title: Profile, format: json, approval: required, cascade: none, scope: project }
          brief:   { title: Brief, format: json, approval: auto_lock, cascade: none, input: true }
          notes:   { title: Notes, format: markdown, approval: auto_lock, cascade: none, input: true }
          result:  { title: Result, format: json, approval: auto_lock, cascade: none }
        stages:
          - id: work
            title: Work
            status: active
            output: result
        """);

    private readonly PipelineRun _run;

    public InputResolverTests()
    {
        _run = new PipelineRun
        {
            ProjectId = Guid.CreateVersion7(),
            PipelineId = "inputs-probe",
            DefinitionHash = "h",
            CurrentStage = "work",
            PackStatus = "active",
            ApprovalMode = ApprovalMode.Advisory,
            StartedAt = new DateTimeOffset(2030, 12, 2, 9, 0, 0, TimeSpan.Zero),
        };
        _stages.Runs.Add(_run);
    }

    private static PipelineDefinition Load(string yaml)
    {
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    private static DeclaredInputs Inputs(string yaml)
    {
        var parsed = PipelineDefinitionLoader.Parse($$"""
            pipeline: p
            version: 1
            title: P
            stages:
              - id: s
                title: S
                status: active
                handler:
                  name: p.h
                  inputs:
            {{string.Join("\n", yaml.Split('\n').Select(l => "          " + l))}}
            """);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!.Stages[0].HandlerInputs!;
    }

    private InputResolver Resolver() => new(new InMemoryDeclaredInputsStore(_stages), new FixedClock(Now));

    private async Task<JsonElement> ResolveAsync(string inputs, StageOutputFact? output = null, StageDefinition? stage = null)
    {
        var result = await Resolver().ResolveAsync(
            new InputRequest(_run, _definition, stage ?? _definition.Stages[0], Inputs(inputs)) { Output = output }, Ct);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    // ---- the acceptance ----

    [Fact]
    public async Task FR509_a_veto_declaring_the_pinned_profile_receives_the_pinned_version()
    {
        var pinned = InputArtifacts.Project(_run, "profile", 2, """{ "name": "v2" }""");
        _stages.Artifacts.Add(InputArtifacts.Project(_run, "profile", 1, """{ "name": "v1" }"""));
        _stages.Artifacts.Add(pinned);
        _stages.Artifacts.Add(InputArtifacts.Project(_run, "profile", 3, """{ "name": "v3, locked after the run started" }"""));
        var run = WithPins(("profile", pinned));

        var result = await Resolver().ResolveAsync(
            new InputRequest(run, _definition, _definition.Stages[0], Inputs("profile: { artifact: profile, version: pinned }")), Ct);

        Assert.Equal("v2", result.Value.GetProperty("profile").GetProperty("name").GetString());
    }

    [Fact]
    public async Task FR509_no_pinned_version_and_an_optional_input_gives_null()
    {
        var values = await ResolveAsync("profile: { artifact: profile, version: pinned, optional: true }");

        Assert.Equal(JsonValueKind.Null, values.GetProperty("profile").ValueKind);
        Assert.Equal(JsonValueKind.Null, new DeclaredInputsFact(values)["profile"].ValueKind);
    }

    [Fact]
    public async Task FR509_a_missing_required_input_fails_the_stage_with_SOURCE_ARTIFACT_MISSING()
    {
        var resolved = await Resolver().ResolveAsync(
            new InputRequest(_run, _definition, _definition.Stages[0], Inputs("profile: { artifact: profile, version: pinned }\nbrief: { artifact: brief }")), Ct);

        Assert.True(resolved.IsFailure);
        Assert.Equal(EngineErrorCodes.SourceArtifactMissing, resolved.Error!.Code);
        Assert.Equal(["profile", "brief"], resolved.Error.Details);
        Assert.Contains("'profile' (profile), 'brief' (brief)", resolved.Error.Message, StringComparison.Ordinal);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Resolver().WithInputsAsync(
            _run, _definition, _definition.Stages[0], Inputs("brief: { artifact: brief }"), null, FactBag.Empty, Ct));
        Assert.Equal((EngineErrorCodes.SourceArtifactMissing, false), (failed.ErrorCode, failed.Transient));
        Assert.StartsWith("Can't run work: ", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR509_no_declaration_leaves_the_facts_unchanged()
    {
        var facts = FactBag.Empty.With(new StageOutputFact("result", ArtifactFormat.Json, "{}"));

        var same = await Resolver().WithInputsAsync(_run, _definition, _definition.Stages[0], null, null, facts, Ct);

        Assert.Same(facts, same);
        Assert.Null(same.Get<DeclaredInputsFact>());
    }

    // ---- each kind ----

    [Fact]
    public async Task FR509_current_is_the_newest_plain_intact_version_not_superseded_rejected_or_a_variant()
    {
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 1, """{ "v": 1 }""", ArtifactStatus.Superseded));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 2, """{ "v": 2 }"""));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 3, """{ "v": 3 }""", ArtifactStatus.Rejected));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 4, """{ "v": 4 }""", variant: "a"));
        var tampered = InputArtifacts.Of(_run, "brief", 5, """{ "v": 5 }""");
        _stages.Artifacts.Add(new Artifact
        {
            ProjectId = tampered.ProjectId,
            PipelineRunId = tampered.PipelineRunId,
            Type = "brief",
            Version = 5,
            Content = """{ "v": 5, "edited": true }""",
            ContentHash = tampered.ContentHash,
            Status = ArtifactStatus.Locked,
        });

        var values = await ResolveAsync("brief: { artifact: brief }");

        Assert.Equal(2, values.GetProperty("brief").GetProperty("v").GetInt32());
    }

    [Fact]
    public async Task FR509_content_is_parsed_by_the_artifacts_format()
    {
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "notes", 1, "[1, 2]"));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 1, "not json"));

        var values = await ResolveAsync("notes: { artifact: notes }\nbrief: { artifact: brief }");

        Assert.Equal(("[1, 2]", "not json"), (values.GetProperty("notes").GetString(), values.GetProperty("brief").GetString()));
    }

    [Fact]
    public async Task FR509_current_of_a_project_scope_artifact_is_the_pinned_version()
    {
        var pinned = InputArtifacts.Project(_run, "profile", 1, """{ "name": "pinned" }""");
        _stages.Artifacts.Add(pinned);
        _stages.Artifacts.Add(InputArtifacts.Project(_run, "profile", 2, """{ "name": "newer" }"""));
        var run = WithPins(("profile", pinned));

        var result = await Resolver().ResolveAsync(new InputRequest(run, _definition, _definition.Stages[0], Inputs("profile: { artifact: profile }")), Ct);

        Assert.Equal("pinned", result.Value.GetProperty("profile").GetProperty("name").GetString());
    }

    [Fact]
    public async Task FR509_all_is_every_locked_or_superseded_version_oldest_first()
    {
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 3, """{ "v": 3 }"""));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 1, """{ "v": 1 }""", ArtifactStatus.Superseded));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 2, """{ "v": 2 }""", ArtifactStatus.Draft));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "brief", 4, """{ "v": 4 }""", ArtifactStatus.Rejected));

        var values = await ResolveAsync("history: { artifact: brief, version: all }");

        Assert.Equal(
            """[{"version":1,"content":{"v":1}},{"version":3,"content":{"v":3}}]""",
            values.GetProperty("history").GetRawText());
    }

    [Fact]
    public async Task FR509_from_runs_is_the_FR357_list_of_label_and_content()
    {
        var earlier = new PipelineRun
        {
            ProjectId = _run.ProjectId,
            PipelineId = "inputs-probe",
            DefinitionHash = "h",
            CurrentStage = "work",
            PackStatus = "completed",
            Status = GenericRunStatus.Completed,
            StartedAt = new DateTimeOffset(2030, 11, 30, 6, 0, 0, TimeSpan.Zero),
            CompletedAt = new DateTimeOffset(2030, 11, 30, 7, 0, 0, TimeSpan.Zero),
        };
        _stages.Runs.Add(earlier);
        _stages.Artifacts.Add(InputArtifacts.Of(earlier, "result", 1, """{ "score": 7 }"""));
        _stages.OutcomeScores.Add(new OutcomeScore
        {
            PipelineRunId = earlier.Id,
            Metric = "hit",
            Value = 1,
            Score = 1,
            MetricDeclared = true,
            ObservedAt = earlier.CompletedAt!.Value,
        });

        var values = await ResolveAsync("earlier: { from_runs: { pipeline: inputs-probe, artifact: result, window: 7d, with_outcomes: true } }");

        Assert.Equal(
            """[{"label":"2030-11-30T06:00:00Z","content":{"score":7},"outcomes":[{"metric":"hit","branch":null,"value":1,"prediction":null,"score":1,"observedAt":"2030-11-30T07:00:00Z"}]}]""",
            values.GetProperty("earlier").GetRawText());
    }

    [Fact]
    public async Task FR509_aggregate_is_the_branch_outputs_of_the_aggregating_stage()
    {
        var definition = Load("""
            pipeline: inputs-probe
            version: 1
            title: Inputs probe
            start: [forecast]
            artifacts:
              estimate: { title: Estimate, format: json, approval: auto_lock, cascade: none }
              combined: { title: Combined, format: json, approval: auto_lock, cascade: none }
            stages:
              - id: forecast
                title: Forecast
                status: active
                agent: { key: a }
                agents:
                  - { key: a, job_type: stage.run }
                  - { key: b, job_type: stage.run }
                fan_out: { agents: [a, b] }
                output: estimate
              - id: combine
                title: Combine
                status: active
                handler: p.combine
                aggregate: { from: forecast }
                output: combined
            """);
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "estimate", 1, """{ "p": 0.4 }""", variant: "b"));
        _stages.Artifacts.Add(InputArtifacts.Of(_run, "estimate", 2, """{ "p": 0.6 }""", variant: "a"));

        var result = await Resolver().ResolveAsync(new InputRequest(_run, definition, definition.Stages[1], Inputs("branches: aggregate")), Ct);

        Assert.Equal(
            """[{"label":"a","content":{"p":0.6}},{"label":"b","content":{"p":0.4}}]""",
            result.Value.GetProperty("branches").GetRawText());
    }

    [Fact]
    public async Task FR509_outcomes_run_now_and_output()
    {
        _stages.OutcomeScores.Add(new OutcomeScore { PipelineRunId = _run.Id, Metric = "brier", Branch = "a", Value = 1, Score = 0.16, MetricDeclared = true });
        _stages.OutcomeScores.Add(new OutcomeScore { PipelineRunId = _run.Id, Metric = "old", Value = 0, Score = 0, MetricDeclared = true, SupersededAt = Now });

        var values = await ResolveAsync(
            "scores: outcomes\nrun: run\nnow: now\nchecked: output",
            new StageOutputFact("result", ArtifactFormat.Json, """{ "ok": true }"""));

        Assert.Equal("""[{"metric":"brier","branch":"a","value":1,"score":0.16}]""", values.GetProperty("scores").GetRawText());
        Assert.Equal($$"""{"id":"{{_run.Id}}","startedAt":"2030-12-02T09:00:00Z"}""", values.GetProperty("run").GetRawText());
        Assert.Equal("2030-12-02T09:30:00Z", values.GetProperty("now").GetString());
        Assert.True(values.GetProperty("checked").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task FR509_output_of_an_undeclared_artifact_parses_only_objects_and_arrays()
    {
        var values = await ResolveAsync("text: output", new StageOutputFact(string.Empty, ArtifactFormat.Markdown, "42"));

        Assert.Equal("42", values.GetProperty("text").GetString());
    }

    [Fact]
    public async Task FR509_output_is_null_not_an_error_when_the_stage_produced_no_text()
    {
        var values = await ResolveAsync("checked: output", output: null);

        Assert.Equal(JsonValueKind.Null, values.GetProperty("checked").ValueKind);
    }

    [Fact]
    public async Task FR509_validator_warnings_are_the_warnings_stored_for_the_current_version()
    {
        var agentRun = new AgentRun
        {
            PipelineRunId = _run.Id,
            ValidatorFindings = """
                [{ "agent": "checker", "path": "$.items[0]", "claim": "5k", "reason": "Unsourced.", "severity": "warning" },
                 { "agent": "checker", "reason": "Wrong.", "severity": "error" }]
                """,
        };
        _stages.AgentRuns.Add(agentRun);
        var current = InputArtifacts.Of(_run, "result", 1, "{}");
        _stages.Artifacts.Add(new Artifact
        {
            ProjectId = current.ProjectId,
            PipelineRunId = current.PipelineRunId,
            Type = "result",
            Version = 1,
            Content = "{}",
            ContentHash = current.ContentHash,
            Status = ArtifactStatus.Locked,
            AgentRunId = agentRun.Id,
        });

        var values = await ResolveAsync("warnings: { validator_warnings: result }");

        Assert.Equal(
            """[{"agent":"checker","path":"$.items[0]","claim":"5k","reason":"Unsourced."}]""",
            values.GetProperty("warnings").GetRawText());
    }

    [Fact]
    public async Task FR509_inputs_are_written_in_declared_order()
    {
        var values = await ResolveAsync("now: now\nrun: run\nscores: outcomes");

        Assert.Equal(["now", "run", "scores"], values.EnumerateObject().Select(p => p.Name));
    }

    private PipelineRun WithPins(params (string Key, Artifact Version)[] pins)
    {
        var run = new PipelineRun
        {
            Id = _run.Id,
            ProjectId = _run.ProjectId,
            PipelineId = _run.PipelineId,
            DefinitionHash = _run.DefinitionHash,
            CurrentStage = _run.CurrentStage,
            PackStatus = _run.PackStatus,
            StartedAt = _run.StartedAt,
            PinnedArtifacts = pins.ToDictionary(p => p.Key, p => new PinnedArtifact(p.Version.Id, p.Version.Version), StringComparer.Ordinal),
        };
        return run;
    }
}

/// <summary>A clock stopped at <paramref name="now"/>.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

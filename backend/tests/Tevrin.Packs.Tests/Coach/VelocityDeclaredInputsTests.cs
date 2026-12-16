using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Packs.Coach.Tests;

/// <summary>
/// FR-509, FR-518 (1.0.0, §4.121 coach row "Stay"): <c>coach.velocity-load-rules</c> stays compiled and, from
/// <c>impulse-coach</c> version 2, reads the pinned <c>athlete_profile</c> and the run's <c>session_log</c> versions through
/// its declared inputs, resolved by the engine's <see cref="InputResolver"/>. Its findings are those of the 0.9.0 host-read
/// inputs (<see cref="VelocityLoadRulesGuardTests"/>). A run pinned to the 0.9.0 definition (version 1), whose entry
/// declares no inputs, still reads them from the host's <see cref="IVelocityInputsSource"/>.
/// </summary>
public class VelocityDeclaredInputsTests
{
    /// <summary>The 0.8.0–0.9.0 (version 1) <c>impulse-coach</c> definition's hash, as runs started then pinned it.</summary>
    public const string ImpulseCoach090Hash = "35c38cafd90772e0b7ca9c90c529da69b87e69f5646bc6c1ce02725678771dd1";

    private const string Profile = """{ "name": "Sam", "baselineWeeklyKm": 50 }""";

    private const string Log = """{ "sessions": [ { "date": "2026-11-22", "type": "long run", "distanceKm": 50 } ] }""";

    private const string PassingPlan = """
        { "weeks": [ { "week": 1, "sessions": [
          { "date": "2026-11-23", "type": "easy run", "intensity": "easy", "distanceKm": 25 },
          { "date": "2026-11-25", "type": "long run", "intensity": "easy", "distanceKm": 25 } ] } ] }
        """;

    private const string FailingPlan = """
        { "weeks": [ { "week": 1, "sessions": [
          { "date": "2026-11-23", "type": "intervals", "intensity": "hard", "distanceKm": 30 },
          { "date": "2026-11-24", "type": "tempo", "intensity": "hard", "distanceKm": 31 } ] } ] }
        """;

    private static readonly string[] FailingFindings =
    [
        "R1: week 1 volume 61.0 km is +22% over the last actual week's 50.0 km (max +10%)",
        "R2: hard sessions on 2026-11-23 and 2026-11-24 are 24 h apart (min 48 h)",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A host source a version 2 run must not call.</summary>
    private sealed class Unused : IVelocityInputsSource
    {
        public Task<VelocityInputs?> ReadAsync(GuardContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A guard with declared inputs read the host source.");
    }

    private sealed class Host(VelocityInputs? inputs) : IVelocityInputsSource
    {
        public int Calls { get; private set; }

        public Task<VelocityInputs?> ReadAsync(GuardContext context, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(inputs);
        }
    }

    /// <summary>The run's pinned profile (or none) and its session log versions, oldest first.</summary>
    private sealed class Store(Artifact? profile, IReadOnlyList<Artifact> logs) : IDeclaredInputsStore
    {
        public IAgentStageStore Stages => throw new NotSupportedException();

        public Task<Artifact?> CurrentAsync(PipelineRun run, string key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Artifact?> PinnedAsync(PipelineRun run, string key, CancellationToken cancellationToken) =>
            Task.FromResult(key == CoachArtifacts.AthleteProfile ? profile : null);

        public Task<IReadOnlyList<Artifact>> AllVersionsAsync(PipelineRun run, string key, bool projectScope, CancellationToken cancellationToken) =>
            Task.FromResult(key == CoachArtifacts.SessionLog && !projectScope ? logs : []);

        public Task<string?> StoredFindingsAsync(PipelineRun run, Guid agentRunId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<CurrentOutcome>> CurrentScoresAsync(PipelineRun run, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static Artifact Version(string key, int version, string content) =>
        new() { Type = key, Version = version, Content = content };

    private static PipelineDefinition Current()
    {
        var registry = new PipelineRegistry([new CoachPack()], [], Array.Empty<JobHandlerRegistration>());
        Assert.True(registry.TryGet(CoachPack.PipelineId, out var loaded));
        return loaded.Definition!;
    }

    /// <summary>The 0.9.0 definition read back as the resolver reads a stored row (canonical JSON checked against its hash).</summary>
    private static PipelineDefinition Stored090()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "impulse-coach.0.9.0.pipeline.yaml"));
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        return Assert.IsType<PipelineDefinition>(PipelineDefinitionResolver.ParseStored(ImpulseCoach090Hash, DefinitionHash.CanonicalJson(parsed.Definition!)));
    }

    /// <summary>The <c>plan</c> stage's guard facts as the agent stage runner builds them for <paramref name="definition"/>.</summary>
    private static async Task<GuardContext> PlanCheckAsync(PipelineDefinition definition, string plan, Store store)
    {
        var stage = definition.Stages.Single(s => s.Id == "plan");
        var validation = Assert.Single(stage.Validate);
        Assert.Equal(CoachGuardNames.VelocityLoadRules, validation.Guard);
        var run = new PipelineRun { ProjectId = Guid.CreateVersion7(), PipelineId = CoachPack.PipelineId, CurrentStage = stage.Id, StartedAt = DateTimeOffset.UnixEpoch };
        var output = new StageOutputFact(CoachArtifacts.PlanDraft, ArtifactFormat.Json, plan);
        var facts = await new InputResolver(store, TimeProvider.System)
            .WithInputsAsync(run, definition, stage, validation.Inputs, output, FactBag.Empty.With(output), Ct);
        return new GuardContext(run.Id, run.ProjectId, stage.Id, ApprovalMode.Strict, facts);
    }

    private static Store WithProfileAndLog() =>
        new(Version(CoachArtifacts.AthleteProfile, 1, Profile), [Version(CoachArtifacts.SessionLog, 1, Log)]);

    [Fact]
    public void FR518_impulse_coach_is_version_2_and_the_0_9_0_definition_is_version_1()
    {
        Assert.Equal(2, Current().Version);
        Assert.Equal(1, Stored090().Version);
        Assert.Null(Assert.Single(Stored090().Stages.Single(s => s.Id == "plan").Validate).Inputs);
    }

    [Fact]
    public async Task FR509_FR518_version_2_reads_its_inputs_through_FR509_with_the_0_9_0_findings()
    {
        var context = await PlanCheckAsync(Current(), FailingPlan, WithProfileAndLog());

        Assert.NotNull(context.Facts.Get<DeclaredInputsFact>());
        var result = await new VelocityLoadRulesGuard(new Unused()).EvaluateAsync(context, Ct);

        Assert.False(result.Ok);
        Assert.Equal(FailingFindings, result.Reasons);
    }

    [Fact]
    public async Task FR509_FR518_version_2_passes_a_plan_within_the_rules()
    {
        var context = await PlanCheckAsync(Current(), PassingPlan, WithProfileAndLog());

        Assert.True((await new VelocityLoadRulesGuard(new Unused()).EvaluateAsync(context, Ct)).Ok);
    }

    [Fact]
    public async Task FR509_FR518_version_2_without_a_pinned_profile_fails_as_0_9_0_did_not_SOURCE_ARTIFACT_MISSING()
    {
        var context = await PlanCheckAsync(Current(), PassingPlan, new Store(null, [Version(CoachArtifacts.SessionLog, 1, Log)]));

        var result = await new VelocityLoadRulesGuard(new Unused()).EvaluateAsync(context, Ct);

        Assert.Equal(["coach.velocity-load-rules: the run has no athlete_profile."], result.Reasons);
    }

    [Fact]
    public async Task FR509_FR518_version_2_with_a_malformed_plan_fails_as_0_9_0_did()
    {
        var context = await PlanCheckAsync(Current(), "not json", WithProfileAndLog());

        var result = await new VelocityLoadRulesGuard(new Unused()).EvaluateAsync(context, Ct);

        Assert.StartsWith("coach.velocity-load-rules: plan_draft is not valid JSON", Assert.Single(result.Reasons), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR518_a_run_pinned_to_the_0_9_0_definition_reads_from_the_host_with_the_same_findings()
    {
        var context = await PlanCheckAsync(Stored090(), FailingPlan, WithProfileAndLog());
        var host = new Host(new VelocityInputs(Profile, [Log]));

        Assert.Null(context.Facts.Get<DeclaredInputsFact>());
        var result = await new VelocityLoadRulesGuard(host).EvaluateAsync(context, Ct);

        Assert.Equal(1, host.Calls);
        Assert.Equal(FailingFindings, result.Reasons);
    }

    /// <summary>The findings of version 2 (declared inputs) and of the 0.9.0 host path on the same profile and logs.</summary>
    private static async Task<(IReadOnlyList<string> Declared, IReadOnlyList<string> Host)> BothPathsAsync(string plan, string profile, params string[] logs)
    {
        var store = new Store(Version(CoachArtifacts.AthleteProfile, 1, profile), [.. logs.Select((l, n) => Version(CoachArtifacts.SessionLog, n + 1, l))]);
        var declared = await new VelocityLoadRulesGuard(new Unused()).EvaluateAsync(await PlanCheckAsync(Current(), plan, store), Ct);
        var host = await new VelocityLoadRulesGuard(new Host(new VelocityInputs(profile, logs))).EvaluateAsync(await PlanCheckAsync(Stored090(), plan, store), Ct);
        return (declared.Reasons, host.Reasons);
    }

    [Fact]
    public async Task FR509_FR518_version_2_with_no_session_logs_gives_the_host_path_findings()
    {
        var (declared, host) = await BothPathsAsync(FailingPlan, Profile);

        Assert.NotEmpty(host);
        Assert.Equal(host, declared);
    }

    [Fact]
    public async Task FR509_FR518_the_JSON_round_trip_keeps_the_findings_for_escaped_text_and_number_forms()
    {
        const string profile = """{ "name": "Renée é <b>&amp;</b> 🏃", "baselineWeeklyKm": 50.0 }""";
        const string log = """
            { "sessions": [ { "date": "2026-11-22", "type": "long run <é> & é 🏃", "distanceKm": 1e2 },
              { "date": "2026-11-20", "type": "tempo", "intensity": "hard", "distanceKm": 50.0 } ] }
            """;

        var (declared, host) = await BothPathsAsync(FailingPlan, profile, log);

        Assert.NotEmpty(host);
        Assert.DoesNotContain(host, f => f.StartsWith("coach.velocity-load-rules:", StringComparison.Ordinal));
        Assert.Equal(host, declared);
    }
}

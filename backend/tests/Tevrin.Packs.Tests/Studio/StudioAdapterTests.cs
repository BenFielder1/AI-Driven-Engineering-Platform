using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-401, FR-402, FR-404, FR-405: the guards and the render handler as the engine calls them: they read the
/// run's artifacts and fail (never throw) on a missing or unreadable artifact. FR-621 (1.1.0): they are the pack's rules,
/// run through <see cref="StudioRuleHarness"/>.</summary>
public class StudioAdapterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Guid RunId = Guid.CreateVersion7();

    private sealed class Inputs(Dictionary<string, string> artifacts, params ScriptWarning[] warnings) : IStudioInputsSource
    {
        public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
            Task.FromResult(runId == RunId ? artifacts.GetValueOrDefault(artifactKey) : null);

        public Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScriptWarning>>(warnings);
    }

    private sealed class History(TopicHistory? history) : ITopicHistorySource
    {
        public Task<TopicHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken) => Task.FromResult(history);
    }

    private static Dictionary<string, string> Run(params string[] skip)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StudioArtifacts.ChannelProfile] = S.ChannelProfile,
            [StudioArtifacts.ContentBrief] = S.Brief(),
            [StudioArtifacts.Topic] = S.Topic(),
            [StudioArtifacts.ResearchNotes] = S.Notes,
            [StudioArtifacts.Script] = S.ScriptFinal,
            [StudioArtifacts.Package] = S.Package(S.TitleV3),
        };
        foreach (var key in skip)
        {
            all.Remove(key);
        }

        return all;
    }

    private static GuardContext Context(string stage, string? output = null) => new(
        RunId, Guid.CreateVersion7(), stage, ApprovalMode.Advisory,
        output is null ? FactBag.Empty : FactBag.Empty.With(new StageOutputFact("out", ArtifactFormat.Json, output)));

    [Fact]
    public async Task FR401_the_research_guard_rejects_attempt_1_and_passes_attempt_2()
    {
        var guard = StudioRuleHarness.Guard(StudioRules.ResearchGrounding, new Inputs(Run()));

        var rejected = await guard.EvaluateAsync(Context("research", S.NotesAttemptOne), Ct);
        Assert.False(rejected.Ok);
        Assert.Contains("R2: f2's quote isn't in source s1", rejected.Reasons);
        Assert.Contains("R3: f1 states \"2.1\", which isn't in its quote", rejected.Reasons);
        Assert.True((await guard.EvaluateAsync(Context("research", S.Notes), Ct)).Ok);
    }

    [Fact]
    public async Task FR402_FR404_the_script_and_package_guards_check_the_stage_output()
    {
        var script = StudioRuleHarness.Guard(StudioRules.ScriptTraceability, new Inputs(Run()));
        var package = StudioRuleHarness.Guard(StudioRules.PackageRules, new Inputs(Run()));

        // FR-621: check order (S1 before S3).
        Assert.Equal(
            ["S1: sections[0].lines[2] is a claim with no fact ids", "S3: sections[0].lines[1] states \"2.1\", which isn't in its facts (f1)"],
            (await script.EvaluateAsync(Context("write", S.ScriptAttemptOne), Ct)).Reasons);
        Assert.True((await script.EvaluateAsync(Context("write", S.ScriptFinal), Ct)).Ok);
        Assert.Equal(["P1: title is 9 characters; write 20–70"], (await package.EvaluateAsync(Context("package", S.Package(S.TitleTooShort)), Ct)).Reasons);
        Assert.True((await package.EvaluateAsync(Context("package", S.Package(S.TitleV2)), Ct)).Ok);
    }

    [Fact]
    public async Task FR401_FR402_FR404_a_missing_output_artifact_or_unreadable_json_fails_with_a_reason()
    {
        Assert.Equal(
            ["studio.research-grounding: there are no research_notes to check."],
            (await StudioRuleHarness.Guard(StudioRules.ResearchGrounding, new Inputs(Run())).EvaluateAsync(Context("research"), Ct)).Reasons);
        Assert.Equal(
            ["studio.script-traceability: the run has no research_notes."],
            (await StudioRuleHarness.Guard(StudioRules.ScriptTraceability, new Inputs(Run(StudioArtifacts.ResearchNotes))).EvaluateAsync(Context("write", S.ScriptFinal), Ct)).Reasons);
        // FR-621: the finding no longer quotes the JSON parser (§4.130 rule 2: same problem, new wording).
        Assert.StartsWith(
            "studio.package-rules: package is not a JSON object",
            Assert.Single((await StudioRuleHarness.Guard(StudioRules.PackageRules, new Inputs(Run())).EvaluateAsync(Context("package", "{ nope"), Ct)).Reasons),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR401_the_repeat_veto_reads_the_history_and_allowRepeat_skips_it()
    {
        var started = new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);
        var prior = new PriorTopic(Guid.CreateVersion7(), started.AddDays(-200), GenericRunStatus.Completed, started.AddDays(-199), null, S.Topic());
        var history = new History(new TopicHistory(started, [prior]));

        var vetoed = await StudioRuleHarness.Guard(StudioRules.RepeatTopic, new Inputs(Run()), history).EvaluateAsync(Context("scout"), Ct);
        Assert.Equal([$"V1: same topic as run {prior.RunId} started 2026-06-24"], vetoed.Reasons);

        var allowed = Run();
        allowed[StudioArtifacts.ContentBrief] = S.Brief(allowRepeat: true);
        Assert.True((await StudioRuleHarness.Guard(StudioRules.RepeatTopic, new Inputs(allowed), history).EvaluateAsync(Context("scout"), Ct)).Ok);
        // FR-621: the rule's from_runs input can't be resolved without the run (wording only).
        Assert.Equal(
            ["repeat-topic: The run's history couldn't be read."],
            (await StudioRuleHarness.Guard(StudioRules.RepeatTopic, new Inputs(Run()), new History(null)).EvaluateAsync(Context("scout"), Ct)).Reasons);
    }

    [Fact]
    public async Task FR405_render_completes_with_the_production_pack_and_fails_without_a_package()
    {
        var context = new StageHandlerContext(RunId, Guid.CreateVersion7(), "render", FactBag.Empty);

        var done = await StudioRuleHarness.Handler(StudioRules.Render, new Inputs(Run())).ExecuteAsync(context, Ct);
        Assert.Equal(StageHandlerOutcome.Completed, done.Outcome);
        Assert.StartsWith($"# {S.TitleV3}\n", done.Output, StringComparison.Ordinal);

        // FR-621: a missing required input fails the stage with SOURCE_ARTIFACT_MISSING (§4.129), not 0.9.0's message.
        var failed = await StudioRuleHarness.Handler(StudioRules.Render, new Inputs(Run(StudioArtifacts.Package))).ExecuteAsync(context, Ct);
        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.SourceArtifactMissing), (failed.Outcome, failed.ErrorCode));
    }

    [Fact]
    public void Section_5_2_the_sources_hold_at_most_200000_characters_in_all()
    {
        static ContentBrief Brief(params int[] lengths) =>
            new([.. lengths.Select((n, i) => new BriefSource($"s{i + 1}", "t", null, null, new string('x', n)))], null, false);

        Assert.Empty(StudioRuleHarness.BriefLimits(Brief(50_000, 50_000, 50_000, 50_000)));
        Assert.Equal(
            ["content_brief: the sources hold 200,001 characters in all; paste at most 200,000"],
            StudioRuleHarness.BriefLimits(Brief(50_000, 50_000, 50_000, 50_000, 1)));
    }

    [Fact]
    public async Task Section_5_2_the_brief_limits_guard_fails_scout_before_any_agent_and_passes_the_sample()
    {
        var sources = string.Join(",", Enumerable.Range(1, 5).Select(i => $$"""{ "id": "s{{i}}", "title": "t", "text": "{{new string('x', 40_001)}}" }"""));
        var big = Run();
        big[StudioArtifacts.ContentBrief] = $$"""{ "sources": [ {{sources}} ] }""";

        Assert.True((await StudioRuleHarness.Guard(StudioRules.BriefLimits, new Inputs(Run())).EvaluateAsync(Context("scout"), Ct)).Ok);
        Assert.Equal(
            ["content_brief: the sources hold 200,005 characters in all; paste at most 200,000"],
            (await StudioRuleHarness.Guard(StudioRules.BriefLimits, new Inputs(big)).EvaluateAsync(Context("scout"), Ct)).Reasons);
        Assert.Equal(
            ["studio.brief-limits: the run has no content_brief."],
            (await StudioRuleHarness.Guard(StudioRules.BriefLimits, new Inputs(Run(StudioArtifacts.ContentBrief))).EvaluateAsync(Context("scout"), Ct)).Reasons);
    }
}

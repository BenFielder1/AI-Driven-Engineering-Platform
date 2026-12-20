using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-383, §4.79: fit evidence (E1–E3), the deterministic score and bands, and the threshold veto (F1, F2), with
/// examples A and B. FR-518: the fit score and threshold are the <c>fit-score</c> and <c>fit-threshold</c> rules now,
/// invoked through <see cref="CareersRuleHarness"/>; FR-621 (1.1.0): so is the evidence check, the <c>fit-evidence</c> rule.</summary>
public class FitRulesTests
{
    private static Job JobOf(params (string Id, bool Must)[] requirements) =>
        new("Initech", "Platform Engineer", [.. requirements.Select(r => new JobRequirement(r.Id, "text " + r.Id, r.Must))], null);

    private static FitAssessment AssessmentOf(params (string Id, MatchLevel Level)[] matches) =>
        new([.. matches.Select(m => new FitMatch(m.Id, m.Level, m.Level == MatchLevel.Missing ? [] : ["acme-a1"]))], []);

    /// <summary>§4.79 example A: musts r1 met, r2 partial, r3 missing; nices r4 met, r5 missing.</summary>
    private static (Job Job, FitAssessment Assessment) ExampleA() => (
        JobOf(("r1", true), ("r2", true), ("r3", true), ("r4", false), ("r5", false)),
        AssessmentOf(("r1", MatchLevel.Met), ("r2", MatchLevel.Partial), ("r3", MatchLevel.Missing), ("r4", MatchLevel.Met), ("r5", MatchLevel.Missing)));

    /// <summary>§4.79 example B: musts r1 and r2 met; nices r3 met, r4 partial.</summary>
    private static (Job Job, FitAssessment Assessment) ExampleB() => (
        JobOf(("r1", true), ("r2", true), ("r3", false), ("r4", false)),
        AssessmentOf(("r1", MatchLevel.Met), ("r2", MatchLevel.Met), ("r3", MatchLevel.Met), ("r4", MatchLevel.Partial)));

    [Fact]
    public void FR383_example_A_scores_50_weak_and_is_vetoed_with_F1()
    {
        var (job, assessment) = ExampleA();

        var fit = CareersRuleHarness.FitScore(job, assessment);

        Assert.Equal((50, FitBands.Weak), (fit.Score, fit.Band));
        Assert.Equal((2, 1, 2), (fit.Met, fit.Partial, fit.Missing));
        Assert.Equal(["r3"], fit.MustMissing);
        Assert.Equal(["F1: fit 50 is below your threshold 60"], CareersRuleHarness.FitThreshold(fit, SearchProfile.Default, ignoreFitThreshold: false));
    }

    [Fact]
    public void FR383_example_B_scores_93_75_rounded_to_94_strong_and_passes()
    {
        var (job, assessment) = ExampleB();

        var fit = CareersRuleHarness.FitScore(job, assessment);

        Assert.Equal((94, FitBands.Strong), (fit.Score, fit.Band));
        Assert.Empty(fit.MustMissing);
        Assert.Empty(CareersRuleHarness.FitThreshold(fit, SearchProfile.Default, false));
    }

    [Theory]
    [InlineData(100, "strong")]
    [InlineData(75, "strong")]
    [InlineData(74, "good")]
    [InlineData(60, "good")]
    [InlineData(59, "weak")]
    [InlineData(40, "weak")]
    [InlineData(39, "poor")]
    [InlineData(0, "poor")]
    public void FR383_bands(int score, string band) => Assert.Equal(band, CareersRuleHarness.FitBand(score));

    [Fact]
    public void FR383_a_missing_must_caps_the_band_at_weak_without_changing_the_score()
    {
        // 9 nices met and one must missing: 9 / 12 = 75 → strong, capped to weak.
        var job = JobOf([("m", true), .. Enumerable.Range(1, 9).Select(i => ($"n{i}", false))]);
        var assessment = AssessmentOf([("m", MatchLevel.Missing), .. Enumerable.Range(1, 9).Select(i => ($"n{i}", MatchLevel.Met))]);

        var fit = CareersRuleHarness.FitScore(job, assessment);

        Assert.Equal((75, FitBands.Weak), (fit.Score, fit.Band));
        Assert.Equal(["m"], fit.MustMissing);
    }

    [Fact]
    public void FR383_round_half_up_and_unmatched_requirements_count_as_missing()
    {
        // must met (3) + nice partial (0.5) over 3 + 1 + 1 + 1 = 6 → 58.33 → 58; the unmatched nices are missing.
        var job = JobOf(("r1", true), ("r2", false), ("r3", false), ("r4", false));
        var fit = CareersRuleHarness.FitScore(job, AssessmentOf(("r1", MatchLevel.Met), ("r2", MatchLevel.Partial)));
        Assert.Equal((58, 2), (fit.Score, fit.Missing));

        Assert.Equal(50, CareersRuleHarness.FitScore(JobOf(("r1", false)), AssessmentOf(("r1", MatchLevel.Partial))).Score);

        // 1.5 / 4 = 37.5 → 38 (half up), band poor.
        Assert.Equal(38, CareersRuleHarness.FitScore(JobOf(("a", false), ("b", false), ("c", false), ("d", false)),
            AssessmentOf(("a", MatchLevel.Met), ("b", MatchLevel.Partial))).Score);
    }

    [Fact]
    public void FR383_threshold_uses_the_profile_reports_deal_breakers_and_can_be_ignored()
    {
        var fit = new FitResult(70, FitBands.Good, 1, 0, 0, [], [new DealBreakerHit("no relocation", "the job requires moving to Berlin")]);

        Assert.Equal(
            ["F1: fit 70 is below your threshold 75", "F2: deal breaker \"no relocation\": the job requires moving to Berlin"],
            CareersRuleHarness.FitThreshold(fit, new SearchProfile(75), false));
        Assert.Equal(["F2: deal breaker \"no relocation\": the job requires moving to Berlin"], CareersRuleHarness.FitThreshold(fit, SearchProfile.Default, false));
        Assert.Empty(CareersRuleHarness.FitThreshold(fit, new SearchProfile(75), ignoreFitThreshold: true));
        Assert.Equal(60, SearchProfile.Read("""{ "locale": "en-GB" }""").MinFitScore);
    }

    [Fact]
    public void FR383_evidence_E1_E2_E3_one_finding_per_instance()
    {
        var master = CareersSamples.MasterCv;
        var job = JobOf(("r1", true), ("r2", true), ("r3", false));
        var assessment = new FitAssessment(
        [
            new FitMatch("r1", MatchLevel.Met, ["acme-a1", "nope-1"]),
            new FitMatch("r1", MatchLevel.Partial, ["acme-a2"]),
            new FitMatch("r9", MatchLevel.Missing, []),
            new FitMatch("r3", MatchLevel.Partial, []),
        ], []);

        Assert.Equal(
            [
                "E1: requirement r1 is matched 2 times",
                "E1: requirement r2 has no match",
                "E1: matches[2] names requirement \"r9\", which isn't a requirement of the job",
                "E2: matches[3] (r3) is partial but has no evidence",
                "E3: matches[0].evidence[1] \"nope-1\" isn't in the master CV",
            ],
            CareersRuleHarness.FitEvidence(job, assessment, master));
        Assert.Empty(CareersRuleHarness.FitEvidence(job, AssessmentOf(("r1", MatchLevel.Met), ("r2", MatchLevel.Partial), ("r3", MatchLevel.Missing)), master));
    }

    [Fact]
    public async Task FR383_fit_evidence_guard_checks_the_stage_output()
    {
        var ct = TestContext.Current.CancellationToken;
        var inputs = new FakeInputs(new() { [CareersArtifacts.Job] = CareersSamples.Job, [CareersArtifacts.MasterCv] = CareersSamples.MasterCv });
        const string Good = """
            { "matches": [ { "requirementId": "r1", "match": "met", "evidence": ["acme-a1"] }, { "requirementId": "r2", "match": "partial", "evidence": ["acme-a2"] },
              { "requirementId": "r3", "match": "missing" } ], "dealBreakersHit": [], "interviewProbability": 0.6, "offerProbability": 0.2, "reason": "ok" }
            """;
        const string Bad = """{ "matches": [ { "requirementId": "r1", "match": "met", "evidence": ["ghost"] } ], "dealBreakersHit": [] }""";
        var guard = CareersRuleHarness.Guard(CareersRules.FitEvidence, inputs);

        Assert.True((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "assess", CareersArtifacts.FitAssessment, Good), ct)).Ok);
        var bad = await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "assess", CareersArtifacts.FitAssessment, Bad), ct);
        Assert.Equal(["E1: requirement r2 has no match", "E1: requirement r3 has no match", "E3: matches[0].evidence[0] \"ghost\" isn't in the master CV"], bad.Reasons);
        Assert.False((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "assess"), ct)).Ok);
        // FR-621: the finding no longer quotes the JSON parser (§4.130 rule 2: same problem, new wording).
        Assert.StartsWith("careers.fit-evidence: fit_assessment is not a JSON object",
            Assert.Single((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "assess", CareersArtifacts.FitAssessment, "{"), ct)).Reasons),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR383_fit_score_handler_outputs_the_fit_json()
    {
        var runId = Guid.CreateVersion7();
        const string Assessment = """
            { "matches": [ { "requirementId": "r1", "match": "met", "evidence": ["acme-a1"] }, { "requirementId": "r2", "match": "missing" },
              { "requirementId": "r3", "match": "partial", "evidence": ["globex-a1"] } ],
              "dealBreakersHit": [ { "rule": "no relocation", "reason": "Berlin only" } ], "interviewProbability": 0.3, "offerProbability": 0.1, "reason": "r" }
            """;
        var inputs = new FakeInputs(new() { [CareersArtifacts.Job] = CareersSamples.Job, [CareersArtifacts.FitAssessment] = Assessment });

        var result = await CareersRuleHarness.Handler(CareersRules.FitScore, inputs).ExecuteAsync(CareersSamples.Handler(runId, "score"), TestContext.Current.CancellationToken);

        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        // (3 + 0 + 0.5) / 7 = 50 → weak.
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""
                { "score": 50, "band": "weak", "counts": { "met": 1, "partial": 1, "missing": 1 }, "mustMissing": ["r2"],
                  "dealBreakersHit": [ { "rule": "no relocation", "reason": "Berlin only" } ] }
                """),
            JsonNode.Parse(result.Output!)), result.Output);
        Assert.All(inputs.Reads, r => Assert.Equal(runId, r.RunId));
        Assert.Equal(result.Output, (await CareersRuleHarness.Handler(CareersRules.FitScore, inputs).ExecuteAsync(CareersSamples.Handler(runId, "score"), TestContext.Current.CancellationToken)).Output);
        Assert.Equal(StageHandlerOutcome.Failed, (await CareersRuleHarness.Handler(CareersRules.FitScore, new FakeInputs([])).ExecuteAsync(CareersSamples.Handler(runId, "score"), TestContext.Current.CancellationToken)).Outcome);
    }

    /// <summary>FR-518 (1.0.0): the <c>fit-score</c> rule fails a run missing an artifact with 0.9.0's handler message.</summary>
    [Fact]
    public async Task FR518_fit_score_without_an_artifact_fails_with_the_0_9_0_message()
    {
        var ct = TestContext.Current.CancellationToken;
        var noJob = await CareersRuleHarness.Handler(CareersRules.FitScore, new FakeInputs([])).ExecuteAsync(CareersSamples.Handler(Guid.CreateVersion7(), "score"), ct);
        var noAssessment = await CareersRuleHarness.Handler(CareersRules.FitScore, new FakeInputs(new() { [CareersArtifacts.Job] = CareersSamples.Job }))
            .ExecuteAsync(CareersSamples.Handler(Guid.CreateVersion7(), "score"), ct);

        Assert.Equal((StageHandlerOutcome.Failed, "careers.fit-score: the run has no job."), (noJob.Outcome, noJob.Message));
        Assert.Equal((StageHandlerOutcome.Failed, "careers.fit-score: the run has no fit_assessment."), (noAssessment.Outcome, noAssessment.Message));
    }

    [Fact]
    public async Task FR383_fit_threshold_guard_reads_fit_profile_and_posting()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Weak = """{ "score": 50, "band": "weak", "counts": { "met": 2, "partial": 1, "missing": 2 }, "mustMissing": ["r3"], "dealBreakersHit": [] }""";
        var vetoed = new FakeInputs(new() { [CareersArtifacts.Fit] = Weak, [CareersArtifacts.SearchProfile] = """{ "minFitScore": 60 }""", [CareersArtifacts.JobPosting] = """{ "text": "x" }""" });
        var ignored = new FakeInputs(new() { [CareersArtifacts.Fit] = Weak, [CareersArtifacts.JobPosting] = """{ "text": "x", "ignoreFitThreshold": true }""" });

        Assert.Equal(["F1: fit 50 is below your threshold 60"], (await CareersRuleHarness.Guard(CareersRules.FitThreshold, vetoed).EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "score"), ct)).Reasons);
        Assert.True((await CareersRuleHarness.Guard(CareersRules.FitThreshold, ignored).EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "score"), ct)).Ok);
        Assert.True((await CareersRuleHarness.Guard(CareersRules.FitThreshold, new FakeInputs(new() { [CareersArtifacts.Fit] = CareersSamples.Fit })).EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "score"), ct)).Ok);
        Assert.False((await CareersRuleHarness.Guard(CareersRules.FitThreshold, new FakeInputs([])).EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "score"), ct)).Ok);
    }
}

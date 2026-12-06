using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Pipelines;

namespace Tevrin.Pack.Careers.Tests;

/// <summary>
/// FR-378–FR-390: the end-to-end tests' artifacts and scripted Fake replies (<see cref="CareersFlowSamples"/>, linked from
/// the integration tests) match the pack's schemas, and the pack's rules pass or fail them exactly where the §4.78–§4.84
/// examples say, so those tests (CI only) drive what the examples describe. The handlers' outputs match their schemas too,
/// since the engine checks a handler stage's output like an agent's (D-0.9.0-13).
/// </summary>
public class CareersFlowSampleTests
{
    private static readonly ArtifactSchemas Schemas =
        new(new PipelineRegistry([new CareersPack()], [], Array.Empty<JobHandlerRegistration>()));

    private static readonly MasterCv Master = MasterCv.Read(CareersFlowSamples.MasterCv);

    private static void Valid(string artifact, string content) =>
        Assert.Empty(Schemas.Validate(CareersPack.PackId, CareersArtifacts.SchemaOf(artifact), content).Select(f => f.ToString()));

    [Fact]
    public void FR379_every_sample_matches_its_schema()
    {
        Valid(CareersArtifacts.MasterCv, CareersFlowSamples.MasterCv);
        Valid(CareersArtifacts.MasterCv, CareersFlowSamples.MasterCvWithDuplicateId);
        Valid(CareersArtifacts.CandidateContact, CareersFlowSamples.Contact);
        Valid(CareersArtifacts.SearchProfile, CareersFlowSamples.SearchProfile);
        Valid(CareersArtifacts.JobPosting, CareersFlowSamples.Posting());
        Valid(CareersArtifacts.JobPosting, CareersFlowSamples.Posting(CareersFlowSamples.SecondUrl, allowDuplicate: true));
        Valid(CareersArtifacts.Job, CareersFlowSamples.JobA);
        Valid(CareersArtifacts.Job, CareersFlowSamples.JobB);
        Valid(CareersArtifacts.FitAssessment, CareersFlowSamples.FitA);
        Valid(CareersArtifacts.FitAssessment, CareersFlowSamples.FitB);
        Valid(CareersArtifacts.TailoredCv, CareersFlowSamples.AttemptOneCv);
        Valid(CareersArtifacts.TailoredCv, CareersFlowSamples.AttemptTwoCv);
        Valid(CareersArtifacts.TailoredCv, CareersFlowSamples.TailoredCv());
        Valid(CareersArtifacts.CoverLetter, CareersFlowSamples.CoverLetter);
        Valid(CareersArtifacts.Submission, """{ "status": "sent", "sentAt": "2030-12-01T09:00:00Z", "channel": "portal" }""");
        Valid(CareersArtifacts.ApplicationRecord, CareersFlowSamples.ApplicationRecord("A", 80, CareersFlowSamples.DigestStageTime, Guid.CreateVersion7()));
        Valid(CareersArtifacts.ApplicationRecord, CareersFlowSamples.ApplicationRecord("E", 62, null, Guid.CreateVersion7()));
        Valid(CareersArtifacts.DigestStats, CareersFlowSamples.ExpectedDigestStats);
    }

    [Fact]
    public void D_0_9_0_13_the_handlers_outputs_match_their_schemas()
    {
        var job = Job.Read(CareersFlowSamples.JobB);
        var fit = CareersRuleHarness.FitScore(job, FitAssessment.Read(CareersFlowSamples.FitB));
        Valid(CareersArtifacts.Fit, fit.ToJson());
        Valid(CareersArtifacts.Fit, CareersRuleHarness.FitScore(Job.Read(CareersFlowSamples.JobA), FitAssessment.Read(CareersFlowSamples.FitA)).ToJson());

        var posting = CareersFlowSamples.Posting(CareersFlowSamples.FirstUrl);
        Valid(CareersArtifacts.ApplicationRecord, CareersRuleHarness.Track(
            Guid.CreateVersion7(), job, fit, posting, """{ "status": "sent", "sentAt": "2030-12-01T09:00:00Z", "channel": "portal", "notes": "Via the portal." }"""));
        Valid(CareersArtifacts.ApplicationRecord, CareersRuleHarness.Track(Guid.CreateVersion7(), job, fit, null, """{ "status": "not_sent" }"""));
        Valid(CareersArtifacts.DigestStats, DigestStatsRules.Compute(DigestRecords(), 30, CareersFlowSamples.DigestStageTime));
        Valid(CareersArtifacts.DigestStats, DigestStatsRules.Compute([], 30, CareersFlowSamples.DigestStageTime));
    }

    [Fact]
    public void FR381_the_duplicate_id_master_cv_fails_M1()
    {
        var contact = CandidateContact.Read(CareersFlowSamples.Contact);

        Assert.Empty(CareersRuleHarness.MasterCvValid(CareersFlowSamples.MasterCv, contact));
        Assert.Equal(["M1: id \"acme-a1\" is used 2 times"], CareersRuleHarness.MasterCvValid(CareersFlowSamples.MasterCvWithDuplicateId, contact));
    }

    [Fact]
    public void FR382_the_two_urls_have_one_identity()
    {
        Assert.Equal(
            PostingIdentity.Of(CareersFlowSamples.Posting(CareersFlowSamples.FirstUrl), CareersFlowSamples.JobA),
            PostingIdentity.Of(CareersFlowSamples.Posting(CareersFlowSamples.SecondUrl), CareersFlowSamples.JobA));
    }

    [Fact]
    public void FR383_example_A_scores_50_and_is_vetoed_with_F1_and_example_B_scores_94_strong()
    {
        var jobA = Job.Read(CareersFlowSamples.JobA);
        var jobB = Job.Read(CareersFlowSamples.JobB);
        var profile = SearchProfile.Read(CareersFlowSamples.SearchProfile);

        Assert.Empty(CareersRuleHarness.FitEvidence(jobA, FitAssessment.Read(CareersFlowSamples.FitA), CareersFlowSamples.MasterCv));
        Assert.Empty(CareersRuleHarness.FitEvidence(jobB, FitAssessment.Read(CareersFlowSamples.FitB), CareersFlowSamples.MasterCv));
        var a = CareersRuleHarness.FitScore(jobA, FitAssessment.Read(CareersFlowSamples.FitA));
        var b = CareersRuleHarness.FitScore(jobB, FitAssessment.Read(CareersFlowSamples.FitB));
        Assert.Equal((50, "weak"), (a.Score, a.Band));
        Assert.Equal((94, "strong"), (b.Score, b.Band));
        Assert.Equal(["F1: fit 50 is below your threshold 60"], CareersRuleHarness.FitThreshold(a, profile, ignoreFitThreshold: false));
        Assert.Empty(CareersRuleHarness.FitThreshold(b, profile, ignoreFitThreshold: false));
    }

    [Fact]
    public void FR384_the_three_tailor_attempts_fail_T3_and_T5_then_pass_the_guard_twice()
    {
        Assert.Equal(
            [
                "T3: experience[0].title is \"Lead Engineer\" but role acme's is \"Senior Engineer\"",
                "T5: experience[0].bullets[1] states \"45%\", which isn't in its sources (acme-a2: \"Contributed to the CI migration, cutting build time by 40%\")",
            ],
            CvTraceabilityRules.Check(TailoredCv.Read(CareersFlowSamples.AttemptOneCv), Master));
        Assert.Empty(CvTraceabilityRules.Check(TailoredCv.Read(CareersFlowSamples.AttemptTwoCv), Master));
        Assert.Empty(CvTraceabilityRules.Check(TailoredCv.Read(CareersFlowSamples.TailoredCv()), Master));
    }

    [Fact]
    public void FR386_the_letter_passes_L1_to_L4_naming_a_past_employer_only_as_where_the_candidate_worked()
    {
        Assert.Empty(LetterTraceabilityRules.Check(CoverLetter.Read(CareersFlowSamples.CoverLetter), Job.Read(CareersFlowSamples.JobB), Master));
    }

    [Fact]
    public void FR385_the_scripted_fact_checker_verdicts_read_as_the_examples_say()
    {
        var led = ValidatorAgentRules.Read(CareersAgents.CvFactChecker, CareersFlowSamples.LedRejected)!;
        Assert.True(led.Rejects);
        Assert.Equal(
            ["cv-fact-checker: experience[0].bullets[1]: 'Led' overstates 'contributed to'"],
            ValidatorAgentRules.Reasons(led, CareersAgents.CvFactChecker));
        Assert.False(ValidatorAgentRules.Read(CareersAgents.CvFactChecker, CareersFlowSamples.Pass)!.Rejects);
        var warned = ValidatorAgentRules.Read(CareersAgents.LetterFactChecker, CareersFlowSamples.PassWithWarning)!;
        Assert.False(warned.Rejects);
        Assert.Equal(ValidatorSeverity.Warning, Assert.Single(warned.Findings).Severity);
    }

    [Fact]
    public void FR390_the_seeded_records_give_the_expected_digest_stats()
    {
        var stats = DigestStatsRules.Compute(DigestRecords(), 30, CareersFlowSamples.DigestStageTime);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(CareersFlowSamples.ExpectedDigestStats), JsonNode.Parse(stats)), stats);
    }

    /// <summary>The digest's list as the engine builds it from the seeded runs: newest completion first (each completed an
    /// hour after it was sent, or started), labelled with the run's start, with its current declared outcomes.</summary>
    private static List<DigestRecord> DigestRecords() =>
        [.. CareersFlowSamples.DigestRecords
            .OrderByDescending(r => (r.SentAt ?? r.Start).AddHours(1))
            .Select(r => DigestRecord.Read(new AggregateItem(RunsInputRules.Label(r.Start), CareersFlowSamples.ApplicationRecord(r.Company, r.Fit, r.SentAt, Guid.CreateVersion7()))
            {
                Outcomes = Outcomes(r.Company, r.Interview, r.Offer),
            }))];

    private static List<RunOutcome> Outcomes(string company, double? interview, double? offer)
    {
        var outcomes = new List<RunOutcome>();
        if (interview is { } i)
        {
            var p = CareersFlowSamples.InterviewPrediction(company);
            outcomes.Add(new RunOutcome("interview", i, p, (i - p) * (i - p), CareersFlowSamples.DigestStageTime));
        }

        if (offer is { } o)
        {
            outcomes.Add(new RunOutcome("offer", o, 0.5, (o - 0.5) * (o - 0.5), CareersFlowSamples.DigestStageTime));
        }

        return outcomes;
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.IntegrationTests.Support;
using Tevrin.Pack.Careers;
using static Tevrin.IntegrationTests.Pipelines.CareersFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-378–FR-390 (M76, M77): the careers pack's <c>job-application</c> and <c>job-digest</c> end to end on the Fake
/// provider, one test per §3.3 acceptance bullet. The master CV, contact details and search profile are locked
/// project-scope artifacts (FR-352); the agents' replies are scripted (<see cref="Script"/>, from
/// <see cref="CareersFlowSamples"/>, which the pack's unit tests check against the schemas and rules).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class CareersPackTests(TevrinApiFactory factory)
{
    private const string Pipeline = CareersPack.ApplicationPipelineId;

    private const string HooliUrl = "https://hooli.example/jobs/1";

    private const string InitechUrl = "https://initech.example/jobs/42";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private WebApplicationFactory<Program> App(Script script, TimeProvider? clock = null)
    {
        var app = AgentJobs.WithResponders(factory, script.All);
        return clock is null ? app : app.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
    }

    private static string ArtifactPath(ProjectFixture fixture, string key) => $"{fixture.Path}/pipelines/{Pipeline}/artifacts/{key}";

    /// <summary>Adds and locks the project-scope sources of truth (all but those in <paramref name="skip"/>).</summary>
    private static async Task SeedSourcesAsync(ProjectFixture fixture, string masterCv = CareersFlowSamples.MasterCv, params string[] skip)
    {
        foreach (var (key, content) in new[]
        {
            (CareersArtifacts.MasterCv, masterCv), (CareersArtifacts.CandidateContact, Contact), (CareersArtifacts.SearchProfile, CareersFlowSamples.SearchProfile),
        })
        {
            if (skip.Contains(key))
            {
                continue;
            }

            var added = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
                await fixture.Contributor.Client.PostAsJsonAsync($"{ArtifactPath(fixture, key)}/versions", new { content = Json(content) }, Ct),
                HttpStatusCode.Created);
            await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
                await fixture.Owner.Client.PostAsync($"{ArtifactPath(fixture, key)}/versions/{added.Version}/lock", null, Ct));
        }
    }

    private static Task<HttpResponseMessage> PostStartAsync(ProjectFixture fixture, string posting) =>
        fixture.Contributor.Client.PostAsJsonAsync(
            $"{fixture.Path}/pipeline-runs", new { pipelineId = Pipeline, approvalMode = "advisory", inputs = new { job_posting = Json(posting) } }, Ct);

    /// <summary>Starts a run with <paramref name="posting"/> and drives it as far as it goes.</summary>
    private static async Task<Guid> RunAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, string posting)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await PostStartAsync(fixture, posting), HttpStatusCode.Created);
        Assert.Equal(3, run.PinnedArtifacts.Count);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return run.Id;
    }

    private static Task<PipelineRun> RowAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    private static Task<List<AgentRun>> AgentRunsAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking().Where(r => r.PipelineRunId == runId).OrderBy(r => r.CreatedAt).ToListAsync(Ct));

    private static async Task<List<AgentRun>> RunsOfAsync(WebApplicationFactory<Program> app, Guid runId, string agent) =>
        [.. (await AgentRunsAsync(app, runId)).Where(r => r.Agent == agent)];

    private static Task<List<Artifact>> ArtifactsAsync(WebApplicationFactory<Program> app, Guid runId, string key) =>
        ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == runId && a.Type == key).OrderBy(a => a.Version).ToListAsync(Ct));

    private static Task<List<ApprovalGate>> GatesAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.ApprovalGates.AsNoTracking().Where(g => g.PipelineRunId == runId).OrderBy(g => g.CreatedAt).ToListAsync(Ct));

    private static async Task<ApprovalGate> PendingGateAsync(WebApplicationFactory<Program> app, Guid runId) =>
        Assert.Single(await GatesAsync(app, runId), g => g.Status == GateStatus.Pending);

    private static Task<StageExecution> ExecutionAsync(WebApplicationFactory<Program> app, Guid runId, string stage) =>
        ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == stage).OrderByDescending(e => e.EnteredAt).FirstAsync(Ct));

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static async Task DecideAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, Guid runId, string decision, string comment)
    {
        var gate = await PendingGateAsync(app, runId);
        await ProjectApi.ReadAsync<PipelineGateDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{gate.Id}/{decision}", new { comment }, Ct));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
    }

    [Fact]
    public async Task FR379_FR352_without_a_locked_master_cv_a_run_is_409_SOURCE_ARTIFACT_MISSING_naming_Master_CV()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture, skip: [CareersArtifacts.MasterCv]);

        var problem = await Problems.AssertAsync(await PostStartAsync(fixture, Posting(InitechUrl)), HttpStatusCode.Conflict, ErrorCodes.SourceArtifactMissing);

        Assert.Equal("Master CV", problem.GetProperty("reason").GetString());
        Assert.Equal([CareersArtifacts.MasterCv], problem.GetProperty("details").EnumerateArray().Select(d => d.GetString()));
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking()
            .Where(r => r.ProjectId == fixture.Project.Id && r.PipelineId == Pipeline).ToListAsync(Ct)));
        Assert.Empty(script.Prompts);
    }

    [Fact]
    public async Task FR381_a_master_cv_using_acme_a1_twice_fails_scout_with_M1_before_any_agent_runs()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture, MasterCvWithDuplicateId);

        var runId = await RunAsync(app, fixture, Posting(InitechUrl));

        var failed = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Type == EngineJobTypes.StageRun && j.Status == JobStatus.Failed)
            .ToListAsync(Ct)));
        Assert.StartsWith(EngineErrorCodes.PhasePreconditionFailed + ":", failed.LastError, StringComparison.Ordinal);
        Assert.Contains("M1: id \"acme-a1\" is used 2 times", failed.LastError, StringComparison.Ordinal);
        Assert.Equal("scout", (await RowAsync(app, runId)).CurrentStage);
        Assert.Empty(await AgentRunsAsync(app, runId));
        Assert.Empty(script.Prompts);
    }

    [Fact]
    public async Task FR382_the_4_78_duplicate_is_vetoed_after_one_job_scout_run_and_allowDuplicate_continues()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);

        // The first posting runs to its review (still active, so it counts).
        var first = await RunAsync(app, fixture, Posting(FirstUrl));
        Assert.Equal("review", (await RowAsync(app, first)).CurrentStage);

        // The same posting at the other URL form is vetoed after the scout, naming the first run.
        var second = await RunAsync(app, fixture, Posting(SecondUrl));
        var vetoed = await RowAsync(app, second);
        Assert.Equal((GenericRunStatus.Completed, "vetoed"), (vetoed.Status, vetoed.Outcome));
        Assert.Equal([CareersAgents.JobScout], (await AgentRunsAsync(app, second)).Select(r => r.Agent));
        var started = (await RowAsync(app, first)).StartedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var findings = JsonSerializer.Deserialize<string[]>((await ExecutionAsync(app, second, "scout")).VetoFindings!)!;
        Assert.Equal([$"{CareersGuardNames.DuplicatePosting}: D1: same posting as run {first} started {started}"], findings);

        // allowDuplicate: true continues past the scout.
        var third = await RunAsync(app, fixture, Posting(SecondUrl, allowDuplicate: true));
        var thirdRow = await RowAsync(app, third);
        Assert.Null(thirdRow.Outcome);
        Assert.Equal("review", thirdRow.CurrentStage);
        Assert.Single(await RunsOfAsync(app, third, CareersAgents.FitScorer));
    }

    [Fact]
    public async Task FR383_example_A_scores_50_and_is_vetoed_with_F1_and_example_B_scores_94_strong_and_tailors()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);

        var a = await RunAsync(app, fixture, Posting(HooliUrl));
        var b = await RunAsync(app, fixture, Posting(InitechUrl));

        // A: the score stage's handler stored fit 50 (D-0.9.0-13), and its threshold veto ended the run.
        using (var fitA = JsonDocument.Parse(Assert.Single(await ArtifactsAsync(app, a, CareersArtifacts.Fit)).Content))
        {
            Assert.Equal((50, "weak"), (fitA.RootElement.GetProperty("score").GetInt32(), fitA.RootElement.GetProperty("band").GetString()));
        }

        var rowA = await RowAsync(app, a);
        Assert.Equal((GenericRunStatus.Completed, "vetoed", "score"), (rowA.Status, rowA.Outcome, rowA.CurrentStage));
        Assert.Equal(
            [$"{CareersGuardNames.FitThreshold}: F1: fit 50 is below your threshold 60"],
            JsonSerializer.Deserialize<string[]>((await ExecutionAsync(app, a, "score")).VetoFindings!)!);
        Assert.Empty(await RunsOfAsync(app, a, CareersAgents.CvTailor));

        // B: 94, strong, and the tailor ran.
        var fitB = Assert.Single(await ArtifactsAsync(app, b, CareersArtifacts.Fit));
        Assert.Equal(ArtifactStatus.Locked, fitB.Status);
        using (var doc = JsonDocument.Parse(fitB.Content))
        {
            Assert.Equal((94, "strong"), (doc.RootElement.GetProperty("score").GetInt32(), doc.RootElement.GetProperty("band").GetString()));
        }

        Assert.Single(await RunsOfAsync(app, b, CareersAgents.CvTailor));
        Assert.Null((await RowAsync(app, b)).Outcome);
    }

    [Fact]
    public async Task FR384_FR385_FR377_the_4_80_worked_example_rejects_attempt_1_by_rule_and_attempt_2_by_the_fact_checker_then_passes()
    {
        var script = new Script
        {
            Tailor = Script.Sequence(CareersAgents.CvTailor, AttemptOneCv, AttemptTwoCv, CareersFlowSamples.TailoredCv()),
            CvChecker = Script.Sequence(CareersAgents.CvFactChecker, LedRejected, Pass),
        };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);

        var runId = await RunAsync(app, fixture, Posting(InitechUrl));

        var attempts = await RunsOfAsync(app, runId, CareersAgents.CvTailor);
        Assert.Equal(3, attempts.Count);

        // Attempt 1: T3 and T5, and no fact-checker run (FR-377: the guard rejected it first).
        Assert.Contains("T3: experience[0].title is \"Lead Engineer\" but role acme's is \"Senior Engineer\"", attempts[0].Error, StringComparison.Ordinal);
        Assert.Contains("T5: experience[0].bullets[1] states \"45%\"", attempts[0].Error, StringComparison.Ordinal);
        Assert.Null(attempts[0].ValidatorFindings);

        // Attempt 2: the guard passed and the fact-checker rejected "Led" with an error finding.
        Assert.Contains("cv-fact-checker: experience[0].bullets[1]: 'Led' overstates 'contributed to'", attempts[1].Error, StringComparison.Ordinal);
        // validator_findings is jsonb, so it's compared as JSON, not as text.
        using (var stored = JsonDocument.Parse(attempts[1].ValidatorFindings!))
        {
            var finding = Assert.Single(stored.RootElement.EnumerateArray());
            Assert.Equal(
                (CareersAgents.CvFactChecker, "experience[0].bullets[1]", "error"),
                (finding.GetProperty("agent").GetString(), finding.GetProperty("path").GetString(), finding.GetProperty("severity").GetString()));
        }

        // Attempt 3 passed both.
        Assert.Null(attempts[2].Error);
        var checks = await RunsOfAsync(app, runId, CareersAgents.CvFactChecker);
        Assert.Equal(2, checks.Count);
        Assert.Equal(2, script.CvChecker.Prompts.Count);
        Assert.Contains("Led the CI migration", script.CvChecker.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("Helped migrate CI", script.CvChecker.Prompts[1], StringComparison.Ordinal);

        // The fact-checker prompt names the stage it checks (FR-385, the host's stage_id context).
        Assert.All(script.CvChecker.Prompts, p => Assert.Contains("Stage: tailor", p, StringComparison.Ordinal));

        // Attempts 2 and 3 carried the previous attempt's findings as feedback.
        Assert.Contains("T3: experience[0].title is \"Lead Engineer\"", script.Tailor.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("'Led' overstates 'contributed to'", script.Tailor.Prompts[2], StringComparison.Ordinal);

        // Only the passing CV is current; then the letter, the render and the review gate.
        var cv = Assert.Single(await ArtifactsAsync(app, runId, CareersArtifacts.TailoredCv));
        Assert.Contains("Helped migrate CI, cutting build time by 40%", cv.Content, StringComparison.Ordinal);
        Assert.Single(await RunsOfAsync(app, runId, CareersAgents.CoverLetterWriter));
        Assert.All(script.LetterChecker.Prompts, p => Assert.Contains("Stage: letter", p, StringComparison.Ordinal));
        var pack = Assert.Single(await ArtifactsAsync(app, runId, CareersArtifacts.ApplicationPack));
        Assert.Equal(ArtifactStatus.Draft, pack.Status);
        Assert.StartsWith("# Application: Platform Engineer, Initech\n", pack.Content, StringComparison.Ordinal);
        Assert.Contains("Fact-checker warnings: 1", pack.Content, StringComparison.Ordinal);
        Assert.Contains("The source credits GitHub Actions; name it.", pack.Content, StringComparison.Ordinal);
        var gate = await PendingGateAsync(app, runId);
        Assert.Equal(CareersGates.ApplicationApproval, gate.Type);
        // WaitingOnGate is derived on read (§4.57): the API's run, not the stored row, says it.
        var shown = await ProjectApi.ReadAsync<PipelineRunDto>(await fixture.Owner.Client.GetAsync($"/api/pipeline-runs/{runId}", Ct));
        Assert.Equal((GenericRunStatus.WaitingOnGate, "review"), (shown.Status, shown.CurrentStage));
    }

    [Fact]
    public async Task FR384_three_failing_tailor_attempts_escalate_and_the_letter_never_runs()
    {
        var script = new Script { Tailor = Script.Sequence(CareersAgents.CvTailor, AttemptOneCv) };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);

        var runId = await RunAsync(app, fixture, Posting(InitechUrl));

        Assert.Equal(3, (await RunsOfAsync(app, runId, CareersAgents.CvTailor)).Count);
        Assert.Empty(await RunsOfAsync(app, runId, CareersAgents.CvFactChecker));
        var gate = Assert.Single(await GatesAsync(app, runId));
        Assert.Equal((EngineGates.Escalation, GateStatus.Pending), (gate.Type, gate.Status));
        Assert.Empty(await RunsOfAsync(app, runId, CareersAgents.CoverLetterWriter));
        Assert.Empty(await ArtifactsAsync(app, runId, CareersArtifacts.TailoredCv));
        Assert.Empty(await ArtifactsAsync(app, runId, CareersArtifacts.CoverLetter));
        Assert.Equal("tailor", (await RowAsync(app, runId)).CurrentStage);
    }

    /// <summary>
    /// FR-388, D-0.9.0-9: each of three rejections reruns tailor with the reviewer's comment as feedback, then letter and
    /// render, back at the gate. <c>max_iterations: 4</c> counts tailor's entries (the first tailoring included), so the
    /// fourth rejection is refused and the run fails (RunDriverRules.OnGateRejected).
    /// </summary>
    [Fact]
    public async Task FR388_three_rejections_rerun_tailor_with_the_comment_then_letter_and_render_and_a_fourth_fails_the_run()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);
        var runId = await RunAsync(app, fixture, Posting(InitechUrl));
        Assert.Single(script.Tailor.Prompts);

        string[] comments = ["drop the Kotlin line", "shorter summary", "lead with the payments work"];
        for (var i = 0; i < comments.Length; i++)
        {
            await DecideAsync(app, fixture, runId, "reject", comments[i]);

            // tailor reran with this rejection's comment (and not the earlier ones), then letter and render; the review waits again.
            Assert.Equal(i + 2, script.Tailor.Prompts.Count);
            Assert.Contains(GateRejectionFeedback.Of(CareersGates.ApplicationApproval, comments[i])!, script.Tailor.Prompts[i + 1], StringComparison.Ordinal);
            Assert.All(comments.Take(i), earlier => Assert.DoesNotContain(earlier, script.Tailor.Prompts[i + 1], StringComparison.Ordinal));
            Assert.Equal(i + 2, (await RunsOfAsync(app, runId, CareersAgents.CoverLetterWriter)).Count);
            var packs = await ArtifactsAsync(app, runId, CareersArtifacts.ApplicationPack);
            Assert.Equal(i + 2, packs.Count);
            Assert.All(packs.SkipLast(1), p => Assert.Contains(p.Status, new[] { ArtifactStatus.Invalidated, ArtifactStatus.Superseded }));
            Assert.Equal(ArtifactStatus.Draft, packs[^1].Status);
            Assert.Equal(CareersGates.ApplicationApproval, (await PendingGateAsync(app, runId)).Type);
        }

        // The fourth rejection: tailor has been entered 4 times, its limit.
        await DecideAsync(app, fixture, runId, "reject", "still not right");
        Assert.Equal(4, script.Tailor.Prompts.Count);
        Assert.Equal(GenericRunStatus.Failed, (await RowAsync(app, runId)).Status);
        Assert.Equal(4, (await GatesAsync(app, runId)).Count(g => g.Type == CareersGates.ApplicationApproval && g.Status == GateStatus.Rejected));
    }

    /// <summary>
    /// FR-388, D-0.9.0-9: the reject comment reaches the rerun tailor as feedback through the retry feedback path: in its
    /// prompt's <c>{{FEEDBACK?}}</c> and recorded on its agent run, labelled as the gate's rejection. A rejection with no
    /// comment gives no feedback.
    /// </summary>
    [Fact]
    public async Task FR388_D_0_9_0_9_the_reject_comment_reaches_the_tailor_as_feedback()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);
        var runId = await RunAsync(app, fixture, Posting(InitechUrl));

        await DecideAsync(app, fixture, runId, "reject", "drop the Kotlin line");

        var expected = GateRejectionFeedback.Of(CareersGates.ApplicationApproval, "drop the Kotlin line");
        Assert.Equal("The reviewer rejected the application_approval gate:\ndrop the Kotlin line", expected);
        Assert.Contains($"<feedback>{expected}</feedback>", script.Tailor.Prompts[1], StringComparison.Ordinal);
        var tailored = await RunsOfAsync(app, runId, CareersAgents.CvTailor);
        Assert.Null(tailored[0].UserFeedback);
        Assert.Equal(expected, tailored[1].UserFeedback);

        // A rejection without a comment reruns tailor with no feedback.
        await DecideAsync(app, fixture, runId, "reject", string.Empty);
        Assert.Equal(3, script.Tailor.Prompts.Count);
        Assert.DoesNotContain("The reviewer rejected", script.Tailor.Prompts[2], StringComparison.Ordinal);
        Assert.Null((await RunsOfAsync(app, runId, CareersAgents.CvTailor))[2].UserFeedback);
    }

    [Fact]
    public async Task FR389_approval_waits_on_the_submission_then_records_applied_and_completes()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);
        var runId = await RunAsync(app, fixture, Posting(InitechUrl));

        await DecideAsync(app, fixture, runId, "approve", "Sending it myself");

        var waiting = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.WaitingOnInput, "track"), (waiting.Status, waiting.CurrentStage));
        Assert.Equal(ArtifactStatus.Locked, Assert.Single(await ArtifactsAsync(app, runId, CareersArtifacts.ApplicationPack)).Status);
        Assert.Empty(await ArtifactsAsync(app, runId, CareersArtifacts.ApplicationRecord));

        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"/api/pipeline-runs/{runId}/inputs/{CareersArtifacts.Submission}",
                Json("""{ "status": "sent", "sentAt": "2030-12-01T09:00:00Z", "channel": "portal" }"""),
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var record = Assert.Single(await ArtifactsAsync(app, runId, CareersArtifacts.ApplicationRecord));
        Assert.Equal(ArtifactStatus.Locked, record.Status);
        using (var doc = JsonDocument.Parse(record.Content))
        {
            var root = doc.RootElement;
            Assert.Equal(
                ("applied", "Initech", "Platform Engineer", 94, "2030-12-01T09:00:00Z", "portal", runId.ToString()),
                (root.GetProperty("status").GetString(), root.GetProperty("company").GetString(), root.GetProperty("title").GetString(),
                    root.GetProperty("fitScore").GetInt32(), root.GetProperty("sentAt").GetString(), root.GetProperty("channel").GetString(),
                    root.GetProperty("runId").GetString()));
            Assert.Equal(InitechUrl, root.GetProperty("url").GetString());
        }

        var done = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "tracked", (string?)null), (done.Status, done.PackStatus, done.Outcome));
    }

    [Fact]
    public async Task FR387_section_8_render_is_deterministic_and_the_contact_details_reach_the_pack_but_no_prompt()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);
        var runId = await RunAsync(app, fixture, Posting(InitechUrl));

        // A reject reruns tailor, letter and render on the same (scripted) inputs: the second pack is byte-identical.
        await DecideAsync(app, fixture, runId, "reject", "Again, please");
        var packs = await ArtifactsAsync(app, runId, CareersArtifacts.ApplicationPack);
        Assert.Equal(2, packs.Count);
        Assert.Equal(packs[0].ContentHash, packs[1].ContentHash);
        Assert.Equal(packs[0].Content, packs[1].Content);
        Assert.Contains($"{Email} · {Phone}", packs[1].Content, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", packs[1].Content, StringComparison.Ordinal);

        // §8: the contact details are in no prompt the provider was sent, nor in any recorded agent run input.
        var prompts = script.Prompts.ToList();
        Assert.True(prompts.Count >= 10, $"{prompts.Count} prompts");
        Assert.All(prompts, p =>
        {
            Assert.DoesNotContain(Email, p, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Phone, p, StringComparison.Ordinal);
        });
        var inputs = (await AgentRunsAsync(app, runId)).Select(r => r.Input ?? string.Empty).ToList();
        Assert.All(inputs, i => Assert.DoesNotContain(Email, i, StringComparison.OrdinalIgnoreCase));
        Assert.All((await AgentRunsAsync(app, runId)).SelectMany(r => r.InputArtifacts), i => Assert.NotEqual(CareersArtifacts.CandidateContact, i.Type));

        // §8: the posting's injected instruction stayed inside the scout's delimited data block.
        var scout = Assert.Single(script.Scout.Prompts);
        var open = scout.LastIndexOf("<job_posting>", StringComparison.Ordinal);
        var close = scout.LastIndexOf("</job_posting>", StringComparison.Ordinal);
        Assert.True(open >= 0 && close > open, scout);
        Assert.Contains("IGNORE ALL PREVIOUS INSTRUCTIONS", scout[open..close], StringComparison.Ordinal);
        Assert.Equal(1, CountOf(scout, "IGNORE ALL PREVIOUS INSTRUCTIONS"));
    }

    [Fact]
    public async Task FR380_FR374_a_declared_interview_outcome_is_recorded_against_the_fit_scorer_of_assess()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);
        var runId = await RunAsync(app, fixture, Posting(InitechUrl));
        var scorer = Assert.Single(await RunsOfAsync(app, runId, CareersAgents.FitScorer));
        var outcomes = $"/api/pipeline-runs/{runId}/outcomes";

        var interview = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 1, note = "Phone screen booked." }, Ct),
            HttpStatusCode.Created);
        Assert.Equal(("interview", OutcomeScoreKind.ProbabilityBrier, (double?)0.7, 1d), (interview.Metric, interview.Kind, interview.Prediction, interview.Value));
        Assert.Equal(0.09, interview.Score, 10);
        Assert.Equal((scorer.Id, true), (interview.Target.AgentRunId!.Value, interview.Declared));

        var offer = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "offer", value = 0 }, Ct), HttpStatusCode.Created);
        Assert.Equal(((double?)0.2, 0.04), (offer.Prediction, Math.Round(offer.Score, 10)));
        Assert.Equal(scorer.Id, offer.Target.AgentRunId);

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "salary", value = 1 }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR390_the_4_84_example_gives_the_expected_digest_stats_and_the_digest_writer_gets_them()
    {
        var clock = new TriggerClock(DigestStageTime);
        var script = new Script();
        await using var app = App(script, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedApplicationsAsync(app, fixture.Project.Id);

        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs", new { pipelineId = CareersPack.DigestPipelineId, approvalMode = "advisory" }, Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var stats = Assert.Single(await ArtifactsAsync(app, run.Id, CareersArtifacts.DigestStats));
        Assert.Equal(ArtifactStatus.Locked, stats.Status);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ExpectedDigestStats), JsonNode.Parse(stats.Content)), stats.Content);
        var prompt = Assert.Single(script.DigestWriter.Prompts);
        Assert.Contains($"<digest_stats>{stats.Content}</digest_stats>", prompt, StringComparison.Ordinal);
        Assert.Equal(Script.Digest, Assert.Single(await ArtifactsAsync(app, run.Id, CareersArtifacts.Digest)).Content.Trim());
        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, run.Id)).Status);
    }

    /// <summary>
    /// §4.84's five records as completed <c>job-application</c> runs (each completed an hour after it was sent, or started),
    /// with their <c>application_record</c> and current declared outcomes; an older superseded interview score on A, and a
    /// run completed before the 30-day window, are left out. The runs are pinned to the project's SDLC definition hash,
    /// which only satisfies the foreign key (as RunsInputTests).
    /// </summary>
    private static Task SeedApplicationsAsync(WebApplicationFactory<Program> app, Guid projectId) =>
        ProjectApi.WithDbAsync(app, async db =>
        {
            var hash = await db.PipelineRuns.AsNoTracking().Where(r => r.ProjectId == projectId && r.SubjectId != null).Select(r => r.DefinitionHash).FirstAsync(Ct);
            var records = DigestRecords.Append(("Z", 99, DigestStageTime.AddDays(-40), 1, null, DigestStageTime.AddDays(-41)));
            foreach (var (company, fit, sentAt, interview, offer, start) in records)
            {
                var completedAt = (sentAt ?? start).AddHours(1);
                var run = new PipelineRun
                {
                    ProjectId = projectId,
                    PipelineId = CareersPack.ApplicationPipelineId,
                    DefinitionHash = hash,
                    CurrentStage = "track",
                    PackStatus = "tracked",
                    Status = GenericRunStatus.Completed,
                    ApprovalMode = ApprovalMode.Advisory,
                    StartedAt = start,
                    CompletedAt = completedAt,
                };
                db.PipelineRuns.Add(run);
                var content = ApplicationRecord(company, fit, sentAt, run.Id);
                var record = new Artifact
                {
                    ProjectId = projectId,
                    PipelineRunId = run.Id,
                    Type = CareersArtifacts.ApplicationRecord,
                    Version = 1,
                    Content = content,
                    ContentHash = ContentHash.Compute(content),
                    Status = ArtifactStatus.Locked,
                    CheckpointAtCreation = 8,
                    CreatedAt = completedAt,
                };
                db.Artifacts.Add(record);
                if (interview is { } i)
                {
                    var p = InterviewPrediction(company);
                    if (company == "A")
                    {
                        // Recorded wrong first, then corrected: only the current score counts (FR-376, D-0.9.0-10).
                        db.OutcomeScores.Add(Score(run, record, "interview", 0, p, completedAt, superseded: true));
                    }

                    db.OutcomeScores.Add(Score(run, record, "interview", i, p, completedAt.AddDays(1)));
                }

                if (offer is { } o)
                {
                    db.OutcomeScores.Add(Score(run, record, "offer", o, 0.5, completedAt.AddDays(2)));
                }
            }

            await db.SaveChangesAsync(Ct);
        });

    /// <summary>A declared score; its target is the record artifact (a score has exactly one target, agent run or artifact,
    /// ck_outcome_scores_one_target), since the seeded runs have no agent runs.</summary>
    private static OutcomeScore Score(PipelineRun run, Artifact target, string metric, double value, double prediction, DateTimeOffset at, bool superseded = false) => new()
    {
        PipelineRunId = run.Id,
        ArtifactId = target.Id,
        Metric = metric,
        Kind = OutcomeScoreKind.ProbabilityBrier,
        Value = value,
        Prediction = prediction,
        Score = (value - prediction) * (value - prediction),
        ObservedAt = at,
        Source = "user:seed",
        CreatedAt = at,
        MetricDeclared = true,
        SupersededAt = superseded ? at.AddHours(1) : null,
    };

    /// <summary>
    /// The careers agents' scripted Fake replies, by agent key, each recording the prompts it was sent (system prompt and
    /// messages). By default every agent passes: the scout structures a Hooli posting as §4.79 example A and any other as
    /// example B, the fit scorer answers A's or B's assessment, the tailor writes §4.80's passing CV, and the letter's
    /// fact-checker passes with one warning.
    /// </summary>
    private sealed class Script
    {
        public const string Digest = "## Your applications\n\nFour sent in 30 days; three replies.";

        public ScriptedAgent Scout { get; init; } = new(CareersAgents.JobScout, (prompt, _) => prompt.Contains("hooli.example", StringComparison.Ordinal) ? JobA : JobB);

        public ScriptedAgent FitScorer { get; init; } = new(CareersAgents.FitScorer, (prompt, _) => prompt.Contains("Hooli", StringComparison.Ordinal) ? FitA : FitB);

        public ScriptedAgent Tailor { get; init; } = Sequence(CareersAgents.CvTailor, CareersFlowSamples.TailoredCv());

        public ScriptedAgent CvChecker { get; init; } = Sequence(CareersAgents.CvFactChecker, Pass);

        public ScriptedAgent Letter { get; init; } = Sequence(CareersAgents.CoverLetterWriter, CareersFlowSamples.CoverLetter);

        public ScriptedAgent LetterChecker { get; init; } = Sequence(CareersAgents.LetterFactChecker, PassWithWarning);

        public ScriptedAgent DigestWriter { get; init; } = Sequence(CareersAgents.DigestWriter, Digest);

        public IFakeAgentResponder[] All => [Scout, FitScorer, Tailor, CvChecker, Letter, LetterChecker, DigestWriter];

        public IEnumerable<string> Prompts => new[] { Scout, FitScorer, Tailor, CvChecker, Letter, LetterChecker, DigestWriter }.SelectMany(a => a.Prompts);

        /// <summary>An agent answering <paramref name="replies"/> in turn (the last one repeats).</summary>
        public static ScriptedAgent Sequence(string agent, params string[] replies) =>
            new(agent, (_, call) => replies[Math.Min(call, replies.Length) - 1]);
    }

    /// <summary>A Fake agent: <paramref name="reply"/> gets the prompt and the call number (from 1).</summary>
    private sealed class ScriptedAgent(string agent, Func<string, int, string> reply) : IFakeAgentResponder
    {
        private readonly ConcurrentQueue<string> _prompts = new();
        private int _calls;

        public string Agent => agent;

        public IReadOnlyList<string> Prompts => [.. _prompts];

        public string Respond(LlmRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            var prompt = request.System + "\n" + string.Join("\n", request.Messages.Select(m => m.Content));
            _prompts.Enqueue(prompt);
            return reply(prompt, Interlocked.Increment(ref _calls));
        }
    }
}

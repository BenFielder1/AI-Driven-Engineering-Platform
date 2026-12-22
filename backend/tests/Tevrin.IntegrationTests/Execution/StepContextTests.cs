using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.RepoTools;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using static Tevrin.IntegrationTests.Support.StepConversations;

namespace Tevrin.IntegrationTests.Execution;

/// <summary>
/// FR-628–FR-634 end to end, against PostgreSQL and Git with a scripted Fake model: the step pack, edits through tools,
/// limits and continuations, kept work after a rejection or a crash, and a model without tools.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class StepContextTests(TevrinApiFactory factory)
{
    private const string Secret = "const key = 'AKIAIOSFODNN7EXAMPLE';\n";

    private static readonly string[] FourFiles = ["src/a.js", "src/b.js", "src/c.js", "src/d.js"];

    private static readonly string Spec = "# Spec\n\n## Functional Requirements\n"
        + string.Concat(Enumerable.Range(1, 6).Select(n => $"### FR-{n} Feature {n}\nBody of feature {n}.\n\n"))
        + "## API Contracts\nPOST /api/invoices.\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------- FR-628, FR-629 ----------

    [Fact]
    public async Task FR628_FR629_A_step_gets_what_it_covers_in_full_titles_of_the_rest_and_reads_more_on_demand()
    {
        var conversation = new ScriptedConversation(SdlcAgents.CodeGenerator, new StepScript(
        [
            [new(RepoToolNames.ReadSpecSection, """{"section":"FR-5"}"""), new(RepoToolNames.ReadPlanStep, """{"step":3}""")],
            [Write("src/b.js", "export const b = 1;\n")],
        ]));
        var run = await StartAsync(conversation,
        [
            new(1, "Table", "Task text one.", [new("src/a.js", FileAction.Create)], []),
            new(2, "Endpoint", "Task text two.", [new("src/b.js", FileAction.Create)], [1]) { Covers = ["FR-3"] },
            new(3, "Page", "Task text three.", [new("src/c.js", FileAction.Create)], [2]),
        ], completedThrough: 1);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        var prompt = Assert.Single(conversation.Prompts);
        var all = conversation.Requests[0].System + prompt;
        Assert.Contains("Body of feature 3.", prompt, StringComparison.Ordinal);
        Assert.Contains("Task text two.", prompt, StringComparison.Ordinal);
        Assert.All<int>([1, 2, 4, 5, 6], n =>
        {
            Assert.Contains($"Feature {n}", all, StringComparison.Ordinal);
            Assert.DoesNotContain($"Body of feature {n}.", all, StringComparison.Ordinal);
        });
        Assert.DoesNotContain("Task text one.", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Task text three.", all, StringComparison.Ordinal);

        var results = conversation.Results;
        Assert.Contains("Body of feature 5.", results[0].Content, StringComparison.Ordinal);
        Assert.Contains("Task text three.", results[1].Content, StringComparison.Ordinal);
        Assert.EndsWith("[79 of 80 calls left]", results[0].Content.TrimEnd(), StringComparison.Ordinal); // FR-631
    }

    // ---------- FR-630 ----------

    [Fact]
    public async Task FR630_Undeclared_files_and_ambiguous_passages_are_refused_and_the_commit_has_exactly_the_edits()
    {
        var conversation = new ScriptedConversation(SdlcAgents.CodeGenerator, new StepScript(
        [
            [Write("src/other.js", "x")],
            [Edit("src/a.js", "one", "two")],
            [Edit("src/a.js", "first one", "first two")],
            [Delete("src/b.js")],
        ]));
        var run = await StartAsync(conversation, [new(1, "Edit", "Edit.", [new("src/a.js", FileAction.Modify), new("src/b.js", FileAction.Modify)], [])]);
        using var _ = run.Fixture;
        await CommitAsync(run, new ProducedFile("src/a.js", "first one\nsecond one\n"), new ProducedFile("src/b.js", "old\n"));

        await RunOneAsync(run);

        var results = conversation.Results;
        Assert.Equal([true, true, false, false], results.Select(r => r.IsError));
        Assert.Contains("not a file this step declares", results[0].Content, StringComparison.Ordinal);
        Assert.Contains("occurs 2 times", results[1].Content, StringComparison.Ordinal);
        var step = await StepAsync(run);
        Assert.Equal(StepStatus.Completed, step.Status);
        Assert.Equal([("src/a.js", (bool?)null), ("src/b.js", true)], step.FileManifest!.Select(f => (f.Path, f.Deleted)));
        Assert.Equal("first two\nsecond one\n", await ReadAsync(run, "src/a.js"));
        Assert.Null(await ReadAsync(run, "src/b.js"));
        Assert.Null(await ReadAsync(run, "src/other.js"));
    }

    [Fact]
    public async Task FR630_A_model_without_tools_answers_with_whole_files_which_are_committed()
    {
        var reply = JsonSerializer.Serialize(new { stepNumber = 1, files = new[] { new { path = "src/a.js", content = "export const a = 1;\n" } }, notes = "Whole file." });
        var responder = new ScriptedResponder(SdlcAgents.CodeGenerator, reply);
        var run = await StartAsync(WithoutTools(factory, responder), [new(1, "One", "One.", [new("src/a.js", FileAction.Create)], [])]);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        Assert.Contains("You have no tools in this run", string.Concat(Assert.Single(responder.Requests).Messages.Select(m => m.Content)), StringComparison.Ordinal);
        Assert.Equal(StepStatus.Completed, (await StepAsync(run)).Status);
        Assert.Equal("export const a = 1;\n", await ReadAsync(run, "src/a.js"));
    }

    // ---------- FR-631, FR-632: §4.136's example ----------

    [Fact]
    public async Task FR631_FR632_A_step_of_95_calls_is_one_attempt_with_one_continuation_and_keeps_its_first_edits()
    {
        const string handOff = "a, b and c are written; d is left.";
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            new StepScript(
                [
                    [.. FourFiles.Take(3).Select(p => Write(p, $"// {p}\n"))],
                    .. Enumerable.Range(0, 30).Select(_ => new[] { List(), List(), List() }),
                ])
            {
                AtLimit = $"HAND-OFF\n{handOff}",
            },
            new StepScript([[.. Enumerable.Range(0, 14).Select(_ => List())], [Write("src/d.js", "// src/d.js\n")]]));
        var run = await StartAsync(conversation, [FourFileStep()]);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        Assert.Equal(2, conversation.Requests.Count);
        Assert.Contains(handOff, conversation.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("// src/c.js", conversation.Prompts[1], StringComparison.Ordinal);
        Assert.Equal(conversation.Requests[0].System, conversation.Requests[1].System); // FR-604: the shared part is the same bytes
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 1, 1), (step.Status, step.Attempt, step.Continuations));
        Assert.Equal(FourFiles, step.FileManifest!.Select(f => f.Path));

        var attempt = Assert.Single(await AttemptsAsync(run));
        Assert.Equal((StepAttemptOutcome.Accepted, 1, 95), (attempt.Outcome, attempt.Continuations, attempt.ToolCallCount));
        Assert.Equal([80, 15], attempt.Conversations.Select(c => c.ToolCallCount));
        Assert.Equal([null, attempt.Conversations[0].Id], attempt.Conversations.Select(c => c.ContinuationOf));
        Assert.Equal(attempt.Conversations[1].Id, attempt.Run!.Id);
    }

    [Fact]
    public async Task FR631_FR632_The_owners_40_calls_apply_and_after_two_continuations_the_Guardian_gets_the_edits()
    {
        var endless = new StepScript([.. Enumerable.Range(0, 50).Select(_ => new[] { List() })]) { AtLimit = "HAND-OFF\nEverything is left." };
        var conversation = new ScriptedConversation(SdlcAgents.CodeGenerator, endless);
        var run = await StartAsync(conversation, [FourFileStep()]);
        using var _ = run.Fixture;
        var updated = await ProjectApi.ReadAsync<ProjectDto>(await ProjectApi.PatchAsync(run.Fixture.Owner.Client, run.Fixture.Path, new { maxStepToolCalls = 40 }));
        Assert.Equal(40, updated.MaxStepToolCalls);

        await RunOneAsync(run);

        Assert.Equal(3, conversation.Requests.Count);
        var attempt = Assert.Single(await AttemptsAsync(run));
        Assert.Equal((StepAttemptOutcome.Rejected, 2, 120), (attempt.Outcome, attempt.Continuations, attempt.ToolCallCount));
        Assert.Contains(attempt.Violations, v => v.Message == "The output contains no files.");
    }

    [Fact]
    public async Task FR631_maxStepToolCalls_defaults_to_80_and_only_an_Owner_may_set_it_from_40_to_200()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        Assert.Equal(80, fixture.Project.MaxStepToolCalls);

        var updated = await ProjectApi.ReadAsync<ProjectDto>(await ProjectApi.PatchAsync(fixture.Owner.Client, fixture.Path, new { maxStepToolCalls = 200 }));

        Assert.Equal(200, updated.MaxStepToolCalls);
        await Problems.AssertAsync(await ProjectApi.PatchAsync(fixture.Owner.Client, fixture.Path, new { maxStepToolCalls = 39 }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await ProjectApi.PatchAsync(fixture.Owner.Client, fixture.Path, new { maxStepToolCalls = 201 }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await ProjectApi.PatchAsync(fixture.Contributor.Client, fixture.Path, new { maxStepToolCalls = 90 }), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task FR632_A_crash_resumes_the_same_attempt_from_the_edits_it_had()
    {
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            new StepScript([[Write("src/a.js", "// kept\n")]]) { Crash = true },
            new StepScript([[Write("src/b.js", "// after\n")]]));
        var run = await StartAsync(conversation, [new(1, "Two", "Two.", [new("src/a.js", FileAction.Create), new("src/b.js", FileAction.Create)], [])]);
        using var _ = run.Fixture;
        await RunOneAsync(run);
        var crashed = await StepAsync(run);
        Assert.Equal((StepStatus.InProgress, 1), (crashed.Status, crashed.Attempt));
        Assert.Equal(IStepCheckouts.CheckpointRef(crashed.Id), crashed.CheckpointRef);

        // The checkout is gone with the lost worker; its checkpoint isn't.
        await run.App.Services.GetRequiredService<IStepCheckouts>().RemoveLeftoversAsync(Ct);
        await AgentJobs.RunAsync(run.App, Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id)));

        Assert.Contains("// kept", conversation.Prompts[1], StringComparison.Ordinal);
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 1, 0, (string?)null), (step.Status, step.Attempt, step.Continuations, step.CheckpointRef));
        Assert.Equal(["src/a.js", "src/b.js"], step.FileManifest!.Select(f => f.Path));
        Assert.Equal("// kept\n", await ReadAsync(run, "src/a.js"));
    }

    [Fact]
    public async Task FR632_A_stop_of_the_token_budget_keeps_the_edits_and_uses_no_retry()
    {
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            new StepScript([[Write("src/a.js", "// kept\n")], [List()]]) { LastTurnText = new string('x', 2_000_000) },
            new StepScript([[Write("src/b.js", "// after\n")]]));
        var run = await StartAsync(conversation, [new(1, "Two", "Two.", [new("src/a.js", FileAction.Create), new("src/b.js", FileAction.Create)], [])]);
        using var _ = run.Fixture;
        await SetBudgetAsync(run, 200_000);
        var job = Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id));
        await AgentJobs.RunAsync(run.App, job);
        await EndAsync(run, job);
        var stopped = await StepAsync(run);
        Assert.Equal((StepStatus.Rejected, 1), (stopped.Status, stopped.Attempt));

        await SetBudgetAsync(run, null);
        await PostStartAsync(run);
        await RunOneAsync(run);

        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 1), (step.Status, step.Attempt));
        Assert.Equal("// kept\n", await ReadAsync(run, "src/a.js"));
        Assert.Equal("// after\n", await ReadAsync(run, "src/b.js"));
    }

    [Fact]
    public async Task FR632_A_budget_stop_inside_a_continuation_still_counts_one_continuation()
    {
        var toTheLimit = Enumerable.Range(0, 50).Select(_ => new[] { List() });
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            new StepScript([[Write("src/a.js", "// kept\n")], .. toTheLimit]) { AtLimit = "HAND-OFF\nb is left." },
            new StepScript([[List()]]) { LastTurnText = new string('x', 8_000_000) },
            new StepScript([[Write("src/b.js", "// after\n")]]));
        var run = await StartAsync(conversation, [TwoFileStep()]);
        using var _ = run.Fixture;
        await ProjectApi.WithDbAsync(run.App, db => db.Projects.Where(p => p.Id == run.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.MaxStepToolCalls, 40), Ct));
        await SetBudgetAsync(run, 1_000_000);
        var job = Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id));
        await AgentJobs.RunAsync(run.App, job);
        await EndAsync(run, job);
        await SetBudgetAsync(run, null);
        await PostStartAsync(run);
        await RunOneAsync(run);

        Assert.Contains("b is left.", conversation.Prompts[2], StringComparison.Ordinal);
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 1, 1), (step.Status, step.Attempt, step.Continuations));
        var accepted = Assert.Single(await AttemptsAsync(run), a => a.Outcome == StepAttemptOutcome.Accepted);
        Assert.Equal((1, 41), (accepted.Continuations, accepted.ToolCallCount));
        Assert.Equal([null, accepted.Conversations[0].Id], accepted.Conversations.Select(c => c.ContinuationOf));
    }

    [Fact]
    public async Task FR632_A_step_invalidated_after_its_last_checkpoint_is_not_committed()
    {
        Started? started = null;
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator, new StepScript([[Write("src/a.js", "// late\n")]]) { Before = (1, () => Invalidate(started!)) });
        var run = started = await StartAsync(conversation, [TwoFileStep()]);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        await AssertDroppedAsync(run);
    }

    [Fact]
    public async Task FR632_A_conversation_ends_at_the_turn_that_finds_its_step_changed()
    {
        Started? started = null;
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            new StepScript([[List()], [Write("src/a.js", "// late\n")], [List()], [List()]]) { Before = (1, () => Invalidate(started!)) });
        var run = started = await StartAsync(conversation, [TwoFileStep()]);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        Assert.Equal(2, conversation.Turns.Count);
        Assert.Equal(AgentRunStatus.Failed, Assert.Single(await AgentJobs.RunsAsync(run.App, run.Id)).Status);
        await AssertDroppedAsync(run);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR632_A_succeeded_run_whose_edits_were_lost_is_done_again_in_the_same_attempt(bool continued)
    {
        Started? started = null;
        var touched = (1, (Action)(() => Touch(started!)));
        var all = new StepScript([[Write("src/a.js", "// a\n"), Write("src/b.js", "// b\n")]]);
        StepScript[] scripts = continued
            ? [new([[Write("src/a.js", "// a\n")], .. Enumerable.Repeat(new[] { List() }, 50)]) { AtLimit = "HAND-OFF\nb is left." }, new([[Write("src/b.js", "// b\n")]]) { Before = touched }, all]
            : [all with { Before = touched }, all];
        var conversation = new ScriptedConversation(SdlcAgents.CodeGenerator, scripts);
        var run = started = await StartAsync(conversation, [TwoFileStep()]);
        using var _ = run.Fixture;
        await ProjectApi.WithDbAsync(run.App, db => db.Projects.Where(p => p.Id == run.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.MaxStepToolCalls, 40), Ct));
        await RunOneAsync(run);
        var lost = await StepAsync(run);
        Assert.Equal((StepStatus.InProgress, (string?)null), (lost.Status, lost.CommitSha));
        Assert.Null(await run.App.Services.GetRequiredService<IStepCheckouts>().RestoreAsync(run.Id, lost.Id, Ct));

        await AgentJobs.RunAsync(run.App, Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id)));

        Assert.Equal(scripts.Length, conversation.Requests.Count);
        Assert.DoesNotContain("b is left.", conversation.Prompts[^1], StringComparison.Ordinal);
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 1, 0), (step.Status, step.Attempt, step.Continuations));
        Assert.Equal(["src/a.js", "src/b.js"], step.FileManifest!.Select(f => f.Path));
        Assert.Equal("// a\n", await ReadAsync(run, "src/a.js"));
        Assert.Single(Assert.Single(await AttemptsAsync(run)).Conversations);
    }

    // ---------- FR-630: nothing left to do ----------

    [Fact]
    public async Task FR630_A_step_whose_work_is_already_on_the_branch_completes_with_an_empty_commit_and_a_warning()
    {
        var conversation = new ScriptedConversation(SdlcAgents.CodeGenerator, new StepScript([[Write("src/a.js", "// done\n")]]));
        var run = await StartAsync(conversation, [TwoFileStep()]);
        using var _ = run.Fixture;
        await CommitAsync(run, new ProducedFile("src/a.js", "// done\n"));

        await RunOneAsync(run);

        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 1), (step.Status, step.Attempt));
        Assert.Matches("^[0-9a-f]{40}$", step.CommitSha!);
        Assert.Empty(step.FileManifest!);
        Assert.Equal(ViolationSeverity.Warning, Assert.Single(step.Violations!).Severity);
        Assert.Equal("// done\n", await ReadAsync(run, "src/a.js"));
    }

    [Fact]
    public async Task FR630_A_conversation_that_edits_nothing_is_rejected()
    {
        var run = await StartAsync(new ScriptedConversation(SdlcAgents.CodeGenerator, new StepScript([[List()]])), [TwoFileStep()]);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Rejected, (string?)null), (step.Status, step.CommitSha));
        Assert.Contains(step.Violations!, v => v.Message == "The output contains no files.");
    }

    // ---------- FR-633 ----------

    [Fact]
    public async Task FR633_A_resumed_last_attempt_is_told_its_edits_are_still_there()
    {
        var rejected = new StepScript([[Write("src/a.js", Secret)]]);
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            rejected,
            rejected,
            rejected,
            new StepScript([[Write("src/a.js", "// fourth\n")]]) { Crash = true },
            new StepScript([[Write("src/b.js", "// after\n")]]));
        var run = await StartAsync(conversation, [TwoFileStep()]);
        using var _ = run.Fixture;
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await RunOneAsync(run);
        }

        await AgentJobs.RunAsync(run.App, Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id), j => j.Status == JobStatus.Dead));

        Assert.Contains("Its edits were removed", conversation.Prompts[3], StringComparison.Ordinal);
        Assert.Contains("Its edits are still in the files.", conversation.Prompts[4], StringComparison.Ordinal);
        Assert.Contains("// fourth", conversation.Prompts[4], StringComparison.Ordinal);
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 4), (step.Status, step.Attempt));
    }

    [Fact]
    public async Task FR633_After_a_rejection_the_next_attempt_starts_with_all_four_files_as_left()
    {
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator,
            new StepScript([[.. FourFiles.Select(p => Write(p, p == "src/c.js" ? Secret : $"// {p}\n"))]]),
            new StepScript([[Write("src/c.js", "// fixed\n")]]));
        var run = await StartAsync(conversation, [FourFileStep()]);
        using var _ = run.Fixture;

        await RunOneAsync(run);
        var rejected = await StepAsync(run);
        Assert.Equal((StepStatus.Rejected, 1), (rejected.Status, rejected.Attempt));
        Assert.Contains(rejected.Violations!, v => v.Code == ErrorCodes.Guardian.SecretDetected && v.Path == "src/c.js");
        await RunOneAsync(run);

        Assert.All<string>(["src/a.js", "src/b.js", "src/d.js"], p => Assert.Contains($"// {p}", conversation.Prompts[1], StringComparison.Ordinal));
        Assert.Contains("[SECRET_DETECTED]", conversation.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("Its edits are still in the files.", conversation.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("AKIA", conversation.Prompts[1], StringComparison.Ordinal);
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Completed, 2), (step.Status, step.Attempt));
        Assert.Equal(FourFiles, step.FileManifest!.Select(f => f.Path));
        Assert.Equal("// fixed\n", await ReadAsync(run, "src/c.js"));
    }

    [Fact]
    public async Task FR633_The_last_attempt_starts_clean_and_continue_on_the_escalation_drops_the_edits()
    {
        var conversation = new ScriptedConversation(SdlcAgents.CodeGenerator, new StepScript([[Write("src/a.js", "// marker\n" + Secret)]]));
        var run = await StartAsync(conversation, [new(1, "One", "One.", [new("src/a.js", FileAction.Create)], [])]);
        using var _ = run.Fixture;

        await AgentJobs.RunQueuedAsync(run.App, run.Id);

        Assert.Equal([false, true, true, false], conversation.Prompts.Select(p => p.Contains("// marker", StringComparison.Ordinal)));
        Assert.Contains("Its edits were removed", conversation.Prompts[3], StringComparison.Ordinal);
        Assert.Contains("[SECRET_DETECTED]", conversation.Prompts[3], StringComparison.Ordinal);
        var blocked = await StepAsync(run);
        Assert.Equal((StepStatus.Blocked, 4), (blocked.Status, blocked.Attempt));

        var gate = Assert.Single(await LifecycleSeed.GatesAsync(run.App, run.Id), g => g.Status == GateStatus.Pending);
        var decided = await LifecycleSeed.DecideAsync(run.Fixture.Owner.Client, run.Id, gate.Id, "approve", new { decision = "continue" });

        Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
        var again = await StepAsync(run);
        Assert.Equal((StepStatus.Pending, 0, (string?)null, (string?)null), (again.Status, again.Attempt, again.BaseCommit, again.CheckpointRef));
        Assert.Null(await run.App.Services.GetRequiredService<IStepCheckouts>().RestoreAsync(run.Id, again.Id, Ct));
    }

    // ---------- FR-634 ----------

    [Fact]
    public async Task FR634_A_long_conversation_sends_a_note_instead_of_its_oldest_results()
    {
        var content = string.Concat(Enumerable.Range(1, 250).Select(n => $"// {n} {new string('x', 190)}\n"));
        var read = new[] { new FakeToolCall(RepoToolNames.ReadFile, """{"path":"src/a.js","startLine":1,"endLine":250}""") };
        var conversation = new ScriptedConversation(
            SdlcAgents.CodeGenerator, new StepScript([[Write("src/a.js", content)], .. Enumerable.Repeat(read, 15)]));
        var run = await StartAsync(conversation, [new(1, "One", "One.", [new("src/a.js", FileAction.Create)], [])]);
        using var _ = run.Fixture;

        await RunOneAsync(run);

        Assert.Equal(StepStatus.Completed, (await StepAsync(run)).Status);
        var last = conversation.Turns[^1];
        Assert.True(last.TrimmedExchanges > 1);
        Assert.Equal(16, last.Exchanges.Count);
        Assert.True(last.SentExchanges[1].Results[0].Content.Length < 400);
        Assert.Contains("// 250 ", last.SentExchanges[^1].Results[0].Content, StringComparison.Ordinal);
    }

    // ---------- helpers ----------

    private sealed record Started(WebApplicationFactory<Program> App, ProjectFixture Fixture)
    {
        public Guid Id => Fixture.Project.Id;
    }

    private static PlanStep TwoFileStep() => new(1, "Two", "Two.", [new("src/a.js", FileAction.Create), new("src/b.js", FileAction.Create)], []);

    /// <summary>What a cascade does to a step while its agent works, from another connection.</summary>
    private static void Invalidate(Started run)
    {
        using var scope = run.App.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TevrinDbContext>().ExecutionSteps.Where(s => s.ProjectId == run.Id)
            .ExecuteUpdate(s => s.SetProperty(x => x.Status, StepStatus.Invalidated).SetProperty(x => x.CheckpointRef, (string?)null).SetProperty(x => x.BaseCommit, (string?)null));
    }

    /// <summary>Another change of the step's row while it stays in progress.</summary>
    private static void Touch(Started run)
    {
        using var scope = run.App.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TevrinDbContext>().ExecutionSteps.Where(s => s.ProjectId == run.Id)
            .ExecuteUpdate(s => s.SetProperty(x => x.Title, "Two, renamed"));
    }

    /// <summary>The invalidated step stayed so: its job ended with <c>CONFLICT</c>, nothing is on the branch and its edits are gone.</summary>
    private static async Task AssertDroppedAsync(Started run)
    {
        var step = await StepAsync(run);
        Assert.Equal((StepStatus.Invalidated, (string?)null), (step.Status, step.CommitSha));
        Assert.StartsWith(ErrorCodes.Conflict, Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id)).LastError, StringComparison.Ordinal);
        Assert.Null(await ReadAsync(run, "src/a.js"));
        Assert.Null(await run.App.Services.GetRequiredService<IStepCheckouts>().RestoreAsync(run.Id, step.Id, Ct));
    }

    private static PlanStep FourFileStep() => new(1, "Four files", "Write four files.", [.. FourFiles.Select(p => new DeclaredFile(p, FileAction.Create))], []);

    private Task<Started> StartAsync(ScriptedConversation conversation, PlanStep[] plan, int completedThrough = 0) =>
        StartAsync(WithConversation(factory, conversation), plan, completedThrough);

    /// <summary>A project in execution with <paramref name="plan"/> locked, started: one execution job is queued.</summary>
    private async Task<Started> StartAsync(WebApplicationFactory<Program> app, PlanStep[] plan, int completedThrough = 0)
    {
        var run = new Started(app, await ProjectApi.FixtureAsync(factory));
        await LifecycleSeed.SetProjectAsync(factory, run.Id, Phase.Execution, 4, ApprovalMode.Advisory);
        await LifecycleSeed.AddArtifactAsync(factory, run.Id, SdlcArtifacts.ProjectRequest, content: "# Invoices\n\n## Summary\nManage invoices.");
        await LifecycleSeed.AddArtifactAsync(factory, run.Id, SdlcArtifacts.TechnicalSpecification, content: Spec);
        var artifact = await LifecycleSeed.AddArtifactAsync(factory, run.Id, SdlcArtifacts.ImplementationPlan, content: PlanDocument.Render(SdlcArtifacts.ImplementationPlan, plan));
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.ExecutionSteps.AddRange(plan.Select(p => new ExecutionStep
            {
                ProjectId = run.Id,
                PlanArtifactId = artifact.Id,
                StepNumber = p.Number,
                Title = p.Title,
                Task = p.Task,
                DeclaredFiles = p.Files,
                Dependencies = p.Dependencies,
                Covers = p.Covers ?? [],
                Status = p.Number <= completedThrough ? StepStatus.Completed : StepStatus.Pending,
                Attempt = p.Number <= completedThrough ? 1 : 0,
            }));
            return await db.SaveChangesAsync(Ct);
        });
        await PostStartAsync(run);
        return run;
    }

    private static async Task PostStartAsync(Started run) =>
        await ProjectApi.ReadAsync<ExecutionStateDto>(
            await run.Fixture.Contributor.Client.PostAsJsonAsync($"{run.Fixture.Path}/execution/start", new { }, Ct), HttpStatusCode.Accepted);

    /// <summary>Delivers the project's queued execution job: one attempt.</summary>
    private static async Task RunOneAsync(Started run) =>
        await AgentJobs.RunAsync(run.App, Assert.Single(await LifecycleSeed.JobsAsync(run.App, run.Id), j => j.Type == SdlcJobTypes.Execution && j.Status == JobStatus.Queued));

    /// <summary>Like the worker after a job that failed for good: its ended hooks.</summary>
    private static async Task EndAsync(Started run, Job job)
    {
        await using var scope = run.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        foreach (var hook in scope.ServiceProvider.GetServices<IJobEndedHook>())
        {
            await hook.OnJobEndedAsync(db, new JobEnded(job.Id, job.Type, run.Id, DeadLettered: false, ErrorCodes.BudgetExceeded), Ct);
        }

        await db.SaveChangesAsync(Ct);
    }

    private static Task<int> SetBudgetAsync(Started run, long? budget) =>
        ProjectApi.WithDbAsync(run.App, db => db.Projects.Where(p => p.Id == run.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.TokenBudget, budget), Ct));

    /// <summary>The step the test is about: the first that wasn't seeded as completed.</summary>
    private static async Task<ExecutionStep> StepAsync(Started run) =>
        await ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.AsNoTracking().Where(s => s.ProjectId == run.Id).OrderBy(s => s.StepNumber).FirstAsync(Ct));

    private static async Task<List<StepAttemptDto>> AttemptsAsync(Started run)
    {
        var step = await StepAsync(run);
        return await ProjectApi.ReadAsync<List<StepAttemptDto>>(
            await run.Fixture.Viewer.Client.GetAsync(new Uri($"{run.Fixture.Path}/execution/steps/{step.Id}/attempts", UriKind.Relative), Ct));
    }

    private static async Task<string> BranchAsync(Started run) =>
        await ProjectApi.WithDbAsync(run.App, db => db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == run.Id && v.BranchName != null).Select(v => v.BranchName!).SingleAsync(Ct));

    /// <summary>Puts <paramref name="files"/> on the project branch before the step runs.</summary>
    private static async Task CommitAsync(Started run, params ProducedFile[] files)
    {
        var id = Guid.CreateVersion7();
        await run.App.Services.GetRequiredService<IWorkingCopies>().CommitStepAsync(
            run.Id, await BranchAsync(run), id, files, CodeGeneration.CommitMessage(0, "Base", files.Select(f => f.Path), id), Ct);
    }

    /// <summary>The file's text on the project branch, or <c>null</c> when it isn't there.</summary>
    private static async Task<string?> ReadAsync(Started run, string path)
    {
        var copies = run.App.Services.GetRequiredService<IWorkingCopies>();
        var head = await copies.ResolveCommitAsync(run.Id, $"refs/heads/{await BranchAsync(run)}", Ct);
        return (await copies.ReadTextAtCommitAsync(run.Id, head!, [path], 1_000_000, Ct)).GetValueOrDefault(path);
    }
}

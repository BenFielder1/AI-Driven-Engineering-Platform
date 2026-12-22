using Tevrin.Api.Agents;
using Tevrin.Api.Features.Execution;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Agents;
using Tevrin.Infrastructure.RepoTools;

namespace Tevrin.UnitTests.Agents;

/// <summary>
/// FR-630–FR-632, §4.136: one execution conversation on the engine runner with the step's own edit tools and limits: the
/// edits are in the step's directory, each turn is reported, a limit ends with a hand-off, and a continuation's run names
/// the run it carries on from.
/// </summary>
public sealed class StepConversationStageTests : IDisposable
{
    private static readonly Guid StepId = Guid.CreateVersion7();

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("tevrin-conversation-");
    private readonly List<LlmCompletedTurn> _turns = [];

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task FR630_The_fake_code_generator_writes_the_declared_files_through_the_tools_and_answers_with_notes()
    {
        using var harness = Harness(FakeToolScripts.Explore);
        var tools = Tools(AgentLimits.Execution);

        var outcome = await harness.RunReplyJobAsync(Call(harness, tools, AgentLimits.Execution), "execution");

        Assert.False(outcome.HandOff);
        Assert.True(CodeGeneration.Parse(outcome.Text).IsFailure); // notes, no files
        Assert.True(File.Exists(Path.Combine(_root.FullName, "src", "app.ts")));
        Assert.True(File.Exists(Path.Combine(_root.FullName, "README.md")));
        Assert.Equal(0, harness.Repo.Opened); // its own tools, not a snapshot
        var run = Assert.Single(harness.Store.AgentRuns);
        Assert.Equal(tools.ToJson(), run.ToolCalls);
        Assert.Equal(2, tools.Calls.Count(c => c.Tool == RepoToolNames.WriteFile && c.Error is null));
        Assert.Null(run.ContinuationOf);
        Assert.NotEmpty(_turns);
    }

    [Fact]
    public async Task FR631_FR632_At_the_limit_the_agent_hands_off_once_and_the_run_records_the_limit()
    {
        var limits = AgentLimits.Execution.WithOwnerToolCalls(40);
        using var harness = Harness(FakeToolScripts.Many(60));
        var tools = Tools(limits);

        var outcome = await harness.RunReplyJobAsync(Call(harness, tools, limits), "execution");

        Assert.True(outcome.HandOff);
        var handOff = StepConversation.ReadHandOff(outcome.Text);
        Assert.Equal((false, FakeCodeConversation.NothingWritten), (handOff.Finished, handOff.Text));
        Assert.Equal(40, tools.Calls.Count(c => c.Error is null));
        var output = SdlcAgentRuns.ReadOutput(Assert.Single(harness.Store.AgentRuns).Output)!;
        Assert.Equal(("calls", (bool?)true), (output.Limit, output.HandOff));
    }

    [Fact]
    public async Task FR632_The_token_budget_stops_a_conversation_between_turns_with_its_earlier_edits_kept()
    {
        using var harness = new SdlcAgentStageHarness(SdlcAgents.CodeGenerator, [], new LongSecondTurn(), "Done.");
        harness.Data.Phase = Domain.Lifecycle.Phase.Execution;
        harness.Data.Project.TokenBudget = 200_000;
        var tools = Tools(AgentLimits.Execution);

        var stopped = await Assert.ThrowsAsync<JobFailedException>(() => harness.RunReplyJobAsync(Call(harness, tools, AgentLimits.Execution), "execution"));

        Assert.Equal((ErrorCodes.BudgetExceeded, false), (stopped.ErrorCode, stopped.Transient));
        var run = Assert.Single(harness.Store.AgentRuns);
        Assert.Equal(AgentRunStatus.Failed, run.Status);
        Assert.InRange(run.OutputTokens, 500_000, 510_000); // the text of a turn with calls is counted
        Assert.Equal(RepoToolNames.WriteFile, Assert.Single(tools.Calls).Tool); // the second turn's call never ran
        Assert.Single(_turns);
        Assert.True(File.Exists(Path.Combine(_root.FullName, "src", "app.ts")));
    }

    /// <summary>Writes a file, then says 2,000,000 characters with its next call.</summary>
    private sealed class LongSecondTurn : IFakeToolConversation
    {
        public string Agent => SdlcAgents.CodeGenerator;

        public FakeToolTurn NextTurn(LlmToolRequest toolRequest, string reply) => toolRequest.Exchanges.Count switch
        {
            0 => new FakeToolTurn(string.Empty, [new FakeToolCall(RepoToolNames.WriteFile, """{"path":"src/app.ts","content":"// kept\n"}""")]),
            1 => new FakeToolTurn(new string('x', 2_000_000), [new FakeToolCall(RepoToolNames.ListFiles, """{"path":"."}""")]),
            _ => FakeToolTurn.Answer(reply),
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FR26_FR637_A_stopped_step_job_records_the_turns_it_finished_and_a_redelivery_adds_only_its_own(bool ownJob)
    {
        using var harness = new SdlcAgentStageHarness(SdlcAgents.CodeGenerator, [], new InterruptedOnce(() => new OperationCanceledException()), "Done.");
        harness.Data.Phase = Domain.Lifecycle.Phase.Execution;
        var job = SdlcAgentStageHarness.Job() with { StepId = ownJob ? StepId : null };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunReplyJobAsync(Call(harness, Tools(AgentLimits.Execution), AgentLimits.Execution, job), "execution"));

        var run = Assert.Single(harness.Store.AgentRuns);
        Assert.Equal((AgentRunStatus.Running, null), (run.Status, run.CompletedAt));
        var before = (long)run.InputTokens + run.OutputTokens;
        Assert.Equal(before, harness.Data.Project.TokensUsed);
        Assert.Equal(ownJob, before >= InterruptedOnce.FirstTurnTokens);
        Assert.Equal(ownJob, before > 0);

        await harness.RunReplyJobAsync(Call(harness, Tools(AgentLimits.Execution), AgentLimits.Execution, job with { Attempt = 2 }), "execution");

        Assert.Same(run, Assert.Single(harness.Store.AgentRuns));
        Assert.Equal(AgentRunStatus.Succeeded, run.Status);
        Assert.True(run.InputTokens + run.OutputTokens > before);
        Assert.Equal((long)run.InputTokens + run.OutputTokens, harness.Data.Project.TokensUsed);
    }

    [Fact]
    public async Task FR26_FR636_After_a_retry_the_tokens_of_the_first_try_count_once_against_the_budget()
    {
        using var harness = new SdlcAgentStageHarness(
            SdlcAgents.CodeGenerator, [], new InterruptedOnce(() => new LlmProviderException("The provider is gone.", transient: true, statusCode: 529)), "Done.");
        harness.Data.Phase = Domain.Lifecycle.Phase.Execution;
        harness.Data.Project.TokenBudget = InterruptedOnce.FirstTurnTokens * 3 / 2;
        var job = SdlcAgentStageHarness.Job() with { StepId = StepId };
        Assert.True((await Assert.ThrowsAsync<JobFailedException>(
            () => harness.RunReplyJobAsync(Call(harness, Tools(AgentLimits.Execution), AgentLimits.Execution, job), "execution"))).Transient);
        Assert.InRange(harness.Data.Project.TokensUsed, InterruptedOnce.FirstTurnTokens, harness.Data.Project.TokenBudget.Value);

        await harness.RunReplyJobAsync(Call(harness, Tools(AgentLimits.Execution), AgentLimits.Execution, job with { Attempt = 2 }), "execution");

        Assert.Equal(AgentRunStatus.Succeeded, Assert.Single(harness.Store.AgentRuns).Status);
    }

    /// <summary>The first conversation says 400,000 characters and is then interrupted; later ones write a file and answer.</summary>
    private sealed class InterruptedOnce(Func<Exception> interruption) : IFakeToolConversation
    {
        public const long FirstTurnTokens = 100_000;

        private bool _interrupted;

        public string Agent => SdlcAgents.CodeGenerator;

        public FakeToolTurn NextTurn(LlmToolRequest toolRequest, string reply)
        {
            if (toolRequest.Exchanges.Count == 0)
            {
                return new FakeToolTurn(
                    _interrupted ? string.Empty : new string('x', (int)FirstTurnTokens * 4),
                    [new FakeToolCall(RepoToolNames.WriteFile, """{"path":"src/app.ts","content":"// kept\n"}""")]);
            }

            if (_interrupted)
            {
                return FakeToolTurn.Answer(reply);
            }

            _interrupted = true;
            throw interruption();
        }
    }

    [Fact]
    public async Task FR632_A_continuation_is_its_own_run_that_names_the_run_it_carries_on_from()
    {
        using var harness = Harness([]);
        var job = SdlcAgentStageHarness.Job();
        var first = await harness.RunReplyJobAsync(Call(harness, Tools(AgentLimits.Execution), AgentLimits.Execution, job), "execution");

        var second = await harness.RunReplyJobAsync(
            Call(harness, Tools(AgentLimits.Execution), AgentLimits.Execution, job, continuation: 1, continuationOf: first.RunId), "execution");

        Assert.NotEqual(first.RunId, second.RunId);
        Assert.Equal(AgentRunRules.RunId(job.Id, $"step-{StepId:N}-attempt-1:c1"), second.RunId);
        Assert.Equal(first.RunId, harness.Store.AgentRuns.Single(r => r.Id == second.RunId).ContinuationOf);
    }

    [Fact]
    public async Task FR630_A_file_the_step_does_not_declare_is_refused_and_nothing_is_written()
    {
        const string reply = """{"stepNumber":1,"files":[{"path":"src/other.ts","content":"x"}],"notes":"n"}""";
        using var harness = Harness([], reply);
        var tools = Tools(AgentLimits.Execution);

        await harness.RunReplyJobAsync(Call(harness, tools, AgentLimits.Execution), "execution");

        Assert.NotNull(Assert.Single(tools.Calls).Error);
        Assert.Empty(_root.GetFileSystemInfos());
        Assert.Equal(0, tools.ChangeCount);
    }

    private static SdlcAgentStageHarness Harness(IReadOnlyList<FakeToolCall> script, string? reply = null)
    {
        var harness = new SdlcAgentStageHarness(SdlcAgents.CodeGenerator, [new FakeToolScript(SdlcAgents.CodeGenerator, script)], reply);
        harness.Data.Phase = Domain.Lifecycle.Phase.Execution;
        return harness;
    }

    private RepoToolSession Tools(AgentLimits limits) => new(
        _root.FullName,
        budget: new RepoToolBudget(limits.MaxToolCalls, limits.MaxToolOutputBytes),
        options: new RepoToolSessionOptions
        {
            Edits = new RepoEditScope(["src/app.ts", "README.md"], _ => null),
            ResultSuffix = (used, _) => limits.LeftLine(used),
        });

    private SdlcAgentStageCall Call(
        SdlcAgentStageHarness harness, RepoToolSession tools, AgentLimits limits, JobExecution? job = null, int continuation = 0, Guid? continuationOf = null)
    {
        var pack = StepPack.Build(new StepPackInput
        {
            ProjectBrief = SdlcAgentStageHarness.ProjectRequest,
            ProjectRules = CodeGeneration.ProjectRules(5, null),
            Specification = SpecificationIndex.Parse("# Spec"),
            Steps = [new StepPackStep(1, "App", StepStatus.InProgress, [], "Build the app.", [new("src/app.ts", FileAction.Create), new("README.md", FileAction.Create)])],
            StepNumber = 1,
        });
        return new SdlcAgentStageCall(
            new AgentRunRequest
            {
                ProjectId = harness.Data.Project.Id,
                Agent = SdlcAgents.CodeGenerator,
                Job = job ?? SdlcAgentStageHarness.Job(),
                StepId = StepId,
                RunKey = StepAttemptRecorder.RunKey(StepId, 1, continuation),
                Inputs = StepPackLoader.PromptValues(pack, harness.Data.Project, 1),
                Repo = RepoScope.WorkingTree,
                Conversation = new AgentConversation(tools, new LlmToolLoopOptions
                {
                    MaxTurns = limits.MaxTurns + 1,
                    HandOffPrompt = StepConversation.HandOffPrompt,
                    Trim = new LlmTrimOptions(),
                    OnTurnCompleted = (turn, _) =>
                    {
                        _turns.Add(turn);
                        return Task.CompletedTask;
                    },
                })
                {
                    ContinuationOf = continuationOf,
                },
            },
            ExecutionJobHandler.ReplySpec);
    }
}

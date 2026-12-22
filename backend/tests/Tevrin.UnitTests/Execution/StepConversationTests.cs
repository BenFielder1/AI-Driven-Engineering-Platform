using Tevrin.Api.Agents;
using Tevrin.Api.Features.Execution;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Agents;
using Tevrin.Infrastructure.RepoTools;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-630–FR-632, FR-604: the texts, keys, limits and manifests of an execution conversation.</summary>
public class StepConversationTests
{
    [Theory]
    [InlineData("DONE\nAdded the API.", true, "Added the API.")]
    [InlineData("**Done.**\nAdded it.", true, "Added it.")]
    [InlineData("HAND-OFF\nTests are left.", false, "Tests are left.")]
    [InlineData("Tests are left.", false, "Tests are left.")]
    [InlineData("DONE", true, null)]
    [InlineData("", false, null)]
    [InlineData(null, false, null)]
    public void FR632_The_answer_after_a_limit_is_finished_only_with_DONE_on_its_first_line(string? text, bool finished, string? rest) =>
        Assert.Equal(new HandOffAnswer(finished, rest), StepConversation.ReadHandOff(text));

    [Fact]
    public void FR632_The_hand_off_prompt_is_the_same_text_every_time_and_names_the_cap()
    {
        Assert.Contains("4000 characters", StepConversation.HandOffPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", StepConversation.HandOffPrompt, StringComparison.Ordinal);
        Assert.Same(StepConversation.HandOffPrompt, StepConversation.HandOffPrompt);
    }

    [Fact]
    public void FR628_Notes_are_the_answer_or_the_notes_of_a_whole_file_reply_capped_at_1500()
    {
        Assert.Equal("Added it.", StepConversation.Notes("DONE\nAdded it."));
        Assert.Equal("From JSON", StepConversation.Notes("""{"stepNumber":1,"files":[{"path":"a.js","content":"x"}],"notes":"From JSON"}"""));
        Assert.Null(StepConversation.Notes(" "));
        Assert.True(StepConversation.Notes(new string('n', 5_000))!.Length <= StepConversation.MaxNotesLength + 60);
    }

    [Fact]
    public void FR630_The_fallback_instruction_asks_for_the_1_0_0_JSON_of_this_step()
    {
        var text = StepConversation.FallbackInstruction(7);

        Assert.Contains("\"stepNumber\": 7", text, StringComparison.Ordinal);
        Assert.Contains("no tools", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR632_A_continuations_run_key_adds_its_number_and_the_first_conversation_keeps_the_attempts_key()
    {
        var step = Guid.CreateVersion7();

        Assert.Equal($"step-{step:N}-attempt-2", StepAttemptRecorder.RunKey(step, 2));
        Assert.Equal($"step-{step:N}-attempt-2:c1", StepAttemptRecorder.RunKey(step, 2, 1));
        Assert.Equal($"step-{step:N}-attempt-2:c2", StepAttemptRecorder.RunKey(step, 2, 2));
        Assert.Equal($"step-{step:N}-attempt-2:r1", StepAttemptRecorder.RunKey(step, 2, redo: 1));
        Assert.Equal($"step-{step:N}-attempt-2:r1:c2", StepAttemptRecorder.RunKey(step, 2, 2, 1));
    }

    [Fact]
    public void FR630_A_deleted_file_is_marked_in_the_manifest_and_others_are_not()
    {
        var manifest = CodeGeneration.Manifest(
            [new ProducedFile("b.cs", "x"), new ProducedFile("a.cs", string.Empty, Deleted: true)],
            [new DeclaredFile("a.cs", FileAction.Modify), new DeclaredFile("b.cs", FileAction.Create)]);

        Assert.Equal([("a.cs", (bool?)true), ("b.cs", null)], manifest.Select(m => (m.Path, m.Deleted)));
        Assert.DoesNotContain("deleted", Tevrin.Infrastructure.Persistence.Conversion.TevrinJson.Serialize(manifest[1]), StringComparison.OrdinalIgnoreCase);
    }

    // ---------- FR-631: configuration ----------

    [Fact]
    public void FR631_The_default_limits_are_valid_and_are_the_specs()
    {
        var options = new AgentLimitsOptions();

        Assert.True(new AgentLimitsOptionsValidator().Validate(null, options).Succeeded);
        Assert.Equal((AgentLimits.Execution, AgentLimits.Other), (options.Execution.ToLimits(80), options.Other.ToLimits()));
    }

    [Theory]
    [InlineData(1, 800, 2, 50, 0, "Execution:MaxTurns")]
    [InlineData(60, 0, 2, 50, 0, "Execution:MaxToolOutputKilobytes")]
    [InlineData(60, 800, -1, 50, 0, "Execution:MaxContinuations")]
    [InlineData(60, 800, 2, 0, 0, "Other:MaxToolCalls")]
    [InlineData(60, 800, 2, 50, 1, "Other:MaxContinuations")]
    public void FR631_Limits_an_agent_could_not_work_with_stop_the_host(int turns, int kilobytes, int continuations, int otherCalls, int otherContinuations, string setting)
    {
        var options = new AgentLimitsOptions
        {
            Execution = new ExecutionLimits { MaxTurns = turns, MaxToolOutputKilobytes = kilobytes, MaxContinuations = continuations },
        };
        options.Other.MaxToolCalls = otherCalls;
        options.Other.MaxContinuations = otherContinuations;

        var result = new AgentLimitsOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains($"AgentLimits:{setting}", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("git version 2.43.0", true)]
    [InlineData("git version 2.46.2.windows.1", true)]
    [InlineData("git version 2.38.0\n", true)]
    [InlineData("git version 2.37.7", false)]
    [InlineData("git version 1.99.0", false)]
    [InlineData("nonsense", false)]
    [InlineData(null, false)]
    public void FR637_Readiness_needs_git_2_38(string? output, bool accepted) =>
        Assert.Equal(accepted, Tevrin.Api.Health.GitHealthCheck.Problem(output) is null);

    // ---------- FR-604: the shared part ----------

    [Fact]
    public void FR604_The_code_generators_shared_part_is_byte_identical_for_every_step_and_ends_with_the_plan_outline()
    {
        var template = new EmbeddedPromptLibrary().Template(SdlcAgents.CodeGenerator);
        RenderedPrompt Render(string step) => template.Render(new Dictionary<string, string?>
        {
            ["PROJECT_REQUEST"] = "Todo",
            ["PLAN_OUTLINE"] = "1. One",
            ["MAX_FILES_PER_STEP"] = "5",
            ["STEP_NUMBER"] = step,
            ["THIS_STEP"] = $"Step {step}: {new string('x', int.Parse(step, System.Globalization.CultureInfo.InvariantCulture))}",
        }).Value;

        var (one, two) = (Render("1"), Render("20"));

        Assert.Equal((one.System, one.User[..one.SharedLength]), (two.System, two.User[..two.SharedLength]));
        Assert.EndsWith("</plan_outline>\n\n", one.User[..one.SharedLength], StringComparison.Ordinal);
        Assert.StartsWith("<step number=\"20\">", two.User[two.SharedLength..], StringComparison.Ordinal);
        Assert.DoesNotContain(PromptTemplate.OwnPartMarker, one.User, StringComparison.Ordinal);
    }

    // ---------- the tool session ----------

    [Fact]
    public async Task FR631_FR630_The_session_says_which_limit_it_reached_and_adds_the_fallback_instruction()
    {
        var root = Directory.CreateTempSubdirectory("tevrin-limit-");
        try
        {
            var calls = new RepoToolSession(root.FullName, budget: new RepoToolBudget(1, 1_000), options: new RepoToolSessionOptions { FallbackInstruction = "Answer with JSON." });
            var bytes = new RepoToolSession(root.FullName, budget: new RepoToolBudget(10, 1));
            foreach (var session in new[] { calls, bytes })
            {
                await session.ExecuteAsync(new LlmToolCall("1", RepoToolNames.ListFiles, "{}"), TestContext.Current.CancellationToken);
                await session.ExecuteAsync(new LlmToolCall("2", RepoToolNames.ListFiles, "{}"), TestContext.Current.CancellationToken);
            }

            Assert.Equal((true, LlmToolLoopLimit.Calls), (calls.LimitReached, calls.ReachedLimit));
            Assert.Equal((true, LlmToolLoopLimit.Bytes), (bytes.LimitReached, bytes.ReachedLimit));
            Assert.EndsWith("Answer with JSON.", await calls.FallbackContextAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.EndsWith("</repository_files>", await bytes.FallbackContextAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

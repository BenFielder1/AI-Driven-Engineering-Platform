using System.Runtime.CompilerServices;
using System.Text;
using Tevrin.Api.Agents;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Agents;
using Tevrin.UnitTests.Stack;

namespace Tevrin.UnitTests.Agents;

/// <summary>
/// FR-642, FR-643, FR-645: the Stack Advisor on the engine runner, in the Stack Analyst's place on the <c>analysis</c> stage: its
/// own prompt (golden file <c>Agents/GoldenAdded/stack_advisor.txt</c>), no tools, one corrective attempt, and a
/// <c>stack_profile</c> draft with the hosts settled by code.
/// </summary>
public class SdlcStackAdvisorStageTests
{
    private static SdlcAgentStageHarness Harness(string brief)
    {
        var harness = new SdlcAgentStageHarness(SdlcAgents.StackAdvisor, [], [null]);
        harness.Data.Phase = Domain.Lifecycle.Phase.Analysis;
        harness.Data.Project.Idea = brief;
        return harness;
    }

    private static SdlcAgentStageCall Call(SdlcAgentStageHarness harness, JobExecution job, string? feedback = null, Artifact? previous = null, params string[] connected)
    {
        var (request, spec) = StackAdvisorStage.Build(
            harness.Data.Project, job, feedback, StackTestCatalog.Catalog, connected.ToHashSet(StringComparer.Ordinal), StackAdvisorTestData.OnGitHub, previous);
        return new SdlcAgentStageCall(request, spec);
    }

    [Fact]
    public async Task FR642_The_advisor_runs_on_the_analysis_stage_with_its_own_prompt_and_drafts_a_stack_profile()
    {
        using var harness = Harness("A booking app for a village hall.");
        var job = SdlcAgentStageHarness.Job();

        await harness.RunCallAsync(Call(harness, job, connected: ["netlify"]), "analysis");

        var run = Assert.Single(harness.Store.AgentRuns);
        Assert.Equal((SdlcAgents.StackAdvisor, "analysis", AgentRunStatus.Succeeded), (run.Agent, run.Stage, run.Status));
        var request = Assert.Single(harness.Provider.Requests);
        Assert.Contains("You are the Stack Advisor agent of Tevrin", request.System, StringComparison.Ordinal);
        var user = request.Messages[^1].Content;
        Assert.Contains("<brief>\nA booking app for a village hall.\n</brief>", user, StringComparison.Ordinal);
        Assert.Contains("<connected_providers>\n- Netlify (platform)\n</connected_providers>", user, StringComparison.Ordinal);
        Assert.Equal((0, 0), (harness.Provider.Turns, harness.Repo.Opened)); // no code, no tools
        var draft = Assert.Single(harness.Store.Artifacts);
        Assert.Equal((SdlcArtifacts.StackProfile, ArtifactStatusDraft, (Guid?)job.Id), (draft.Type, draft.Status, draft.AgentRunId));
        var document = StackProfile.Parse(draft.Content).Value.Document;
        Assert.Equal(("fe-nextjs", "deploy-netlify"), (document.Layers.Frontend.Option, document.Hosts.FrontendHost));
        Assert.True(document.Recommendation!.Fits);
    }

    private const Engine.Domain.Artifacts.ArtifactStatus ArtifactStatusDraft = Engine.Domain.Artifacts.ArtifactStatus.Draft;

    [Fact]
    public async Task FR642_An_invalid_answer_gets_one_corrective_attempt_by_the_same_agent()
    {
        using var harness = Harness($"A booking app. {FakeStackAdvisorResponder.InvalidOnceMarker}");
        var job = SdlcAgentStageHarness.Job();

        await harness.RunCallAsync(Call(harness, job), "analysis");

        var runs = harness.Store.AgentRuns;
        Assert.Equal([job.Id, AgentRunRules.RunId(job.Id, AgentOutput.CorrectiveRunKey)], runs.Select(r => r.Id));
        Assert.All(runs, r => Assert.Equal(SdlcAgents.StackAdvisor, r.Agent));
        Assert.StartsWith(StackAdvisor.RejectedPrefix, runs[1].UserFeedback, StringComparison.Ordinal);
        Assert.Contains("You are the Stack Advisor agent", harness.Provider.Requests[1].System, StringComparison.Ordinal);
        Assert.Equal((Guid?)runs[1].Id, Assert.Single(harness.Store.Artifacts).AgentRunId);
    }

    [Fact]
    public async Task FR642_A_second_invalid_answer_fails_with_STACK_PROFILE_INVALID_and_no_draft()
    {
        using var harness = Harness($"A booking app. {FakeStackAdvisorResponder.InvalidMarker}");

        var ex = await Assert.ThrowsAsync<JobFailedException>(() => harness.RunCallAsync(Call(harness, SdlcAgentStageHarness.Job()), "analysis"));

        Assert.Equal(("STACK_PROFILE_INVALID", false), (ex.ErrorCode, ex.Transient));
        Assert.Equal(2, harness.Store.AgentRuns.Count);
        Assert.Empty(harness.Store.Artifacts);
    }

    [Fact]
    public async Task FR642_Nothing_fits_is_a_draft_that_says_so()
    {
        using var harness = Harness($"Sensor firmware. {FakeStackAdvisorResponder.NothingFitsMarker}");

        await harness.RunCallAsync(Call(harness, SdlcAgentStageHarness.Job()), "analysis");

        var document = StackProfile.Parse(Assert.Single(harness.Store.Artifacts).Content).Value.Document;
        Assert.False(document.Recommendation!.Fits);
        Assert.Equal(["frontend", "backend", "data"], StackProfile.Unresolved(document));
    }

    [Fact]
    public async Task FR645_A_rejected_recommendation_and_its_comment_reach_the_advisor()
    {
        using var harness = Harness("A booking app.");
        var previous = new Artifact { Type = SdlcArtifacts.StackProfile, Version = 1, Content = "The rejected recommendation", ContentHash = "h" };

        await harness.RunCallAsync(Call(harness, SdlcAgentStageHarness.Job(), "Use Drizzle.", previous), "analysis");

        var user = Assert.Single(harness.Provider.Requests).Messages[^1].Content;
        Assert.Contains("<previous_profile>\nThe rejected recommendation\n</previous_profile>", user, StringComparison.Ordinal);
        Assert.Contains("<feedback>\nUse Drizzle.\n</feedback>", user, StringComparison.Ordinal);
    }

    [Fact]
    public void FR642_The_advisor_has_its_own_model_setting_and_isnt_part_of_a_whole_run()
    {
        Assert.Contains(SdlcAgents.StackAdvisor, AgentModelRules.SettableAgents);
        Assert.DoesNotContain(SdlcAgents.StackAdvisor, AgentModelRules.AgentsOfRun);
        Assert.Equal("Stack advisor", AgentModelRules.Title(SdlcAgents.StackAdvisor));
    }

    /// <summary>The prompt, pinned like the other agents' (FR-295). <c>UPDATE_ADDED_GOLDEN_PROMPTS=1</c> rewrites this file only.</summary>
    [Fact]
    public void FR642_The_prompt_is_unchanged()
    {
        var actual = GoldenPromptTests.Render(SdlcAgents.StackAdvisor);
        if (Environment.GetEnvironmentVariable("UPDATE_ADDED_GOLDEN_PROMPTS") == "1")
        {
            File.WriteAllText(Path.Combine(SourceDirectory(), "GoldenAdded", "stack_advisor.txt"), actual, new UTF8Encoding(false));
            return;
        }

        Assert.Equal(File.ReadAllText(GoldenPromptTests.GoldenPath(SdlcAgents.StackAdvisor)).ReplaceLineEndings("\n"), actual);
    }

    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}

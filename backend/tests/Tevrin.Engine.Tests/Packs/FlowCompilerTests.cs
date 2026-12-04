using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// FR-458, §4.105 (1.0.0 M90): each flow kind compiles to its 0.8.0 construct. Every compiled flow is also placed in a
/// pipeline and run through the user-pack compiler (definition validator plus user-pack rules), so the constructs are
/// ones the engine accepts.
/// </summary>
public sealed class FlowCompilerTests
{
    private const string BaseYaml = """
        pipeline: panel
        version: 1
        title: Panel
        triggers: [{ kind: manual }]
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [done]
        artifacts:
          question: { title: Question, format: markdown, approval: auto_lock, cascade: none, input: true }
          cases: { title: Cases, format: json, approval: auto_lock, cascade: none, input: true }
          opinion: { title: Opinion, format: markdown, approval: auto_lock, cascade: downstream }
          pro: { title: Pro, format: markdown, approval: auto_lock, cascade: downstream }
          con: { title: Con, format: markdown, approval: auto_lock, cascade: downstream }
          verdict: { title: Verdict, format: json, approval: auto_lock, cascade: none }
        statuses:
          done: { generic: completed }
        stages:
          - id: done
            title: Done
            status: done

        """;

    private static readonly string[] AgentKeys = ["optimist", "pessimist", "realist", "judge", "scorer", "summariser"];

    private static IReadOnlyList<UserPackAgent> Agents { get; } =
        [.. AgentKeys.Select(k => new UserPackAgent(k, k.ToUpperInvariant(), string.Empty, "Give your view.", 1, null, []))];

    private static IReadOnlyList<UserPackArtifactTemplate> Templates { get; } =
    [
        Template("question", UserPackArtifactFormat.Markdown, input: true),
        Template("cases", UserPackArtifactFormat.Json, input: true),
        Template("opinion", UserPackArtifactFormat.Markdown),
        Template("pro", UserPackArtifactFormat.Markdown),
        Template("con", UserPackArtifactFormat.Markdown),
        Template("verdict", UserPackArtifactFormat.Json),
    ];

    [Fact]
    public void FR458_4_105_an_ensemble_of_three_agents_and_an_aggregator_is_a_fan_out_stage_then_an_aggregate_stage()
    {
        var flow = Flow(UserPackFlowKind.Ensemble, """{"agents":["optimist","pessimist","realist"],"aggregator":"judge"}""");

        var compiled = Compile(flow, new FlowStageContext("review", ["question"], "verdict") { BranchOutput = "opinion" });

        Assert.Equal(["review", "review_aggregate"], compiled.Stages.Select(s => s.Id));
        var fanOut = compiled.Stages[0];
        Assert.Equal(["optimist", "pessimist", "realist"], fanOut.FanOut!.Agents);
        Assert.Null(fanOut.FanOut.Count);
        Assert.Equal(["optimist", "pessimist", "realist"], fanOut.Agents.Select(b => b.Key));
        Assert.Equal("user-agent.review.optimist", fanOut.Agents[0].JobType);
        Assert.Equal("opinion", fanOut.Output);
        var aggregate = compiled.Stages[1];
        Assert.Equal("review", aggregate.Aggregate!.From);
        Assert.Equal("judge", aggregate.Agent!.Key);
        Assert.Equal(["question", "opinion"], aggregate.Inputs);
        Assert.Equal("verdict", aggregate.Output);
        Assert.Equal(("review", "review_aggregate"), (compiled.EntryStageId, compiled.ExitStageId));
        AssertValidInPipeline(compiled);
    }

    [Fact]
    public void FR458_4_105_a_conversation_is_a_stage_with_participants_opener_max_turns_and_a_stop_phrase()
    {
        var flow = Flow(UserPackFlowKind.Conversation, """
            {"participants":[{"agent":"optimist","role":"customer"},{"agent":"pessimist","role":"support"}],"opener":"customer","max_turns":6,"stop":{"phrase":"goodbye"}}
            """);

        var compiled = Compile(flow, new FlowStageContext("call", ["question"], "verdict"));

        var stage = Assert.Single(compiled.Stages);
        Assert.Equal([new ConversationParticipant("optimist", "customer"), new ConversationParticipant("pessimist", "support")], stage.Conversation!.Participants);
        Assert.Equal(("customer", 6, "goodbye"), (stage.Conversation.Opener, stage.Conversation.TurnLimit, stage.Conversation.Stop!.Phrase));
        Assert.Equal(["optimist", "pessimist"], stage.Agents.Select(b => b.Key));
        Assert.Null(stage.Agent);
        AssertValidInPipeline(compiled);
    }

    [Fact]
    public void FR458_4_105_a_debate_is_a_parallel_group_with_one_branch_per_side_joined_on_all()
    {
        var flow = Flow(UserPackFlowKind.Debate, """{"branches":[{"name":"pro","agents":["optimist","realist"]},{"name":"con","agents":["pessimist"]}]}""");
        var context = new FlowStageContext("debate", ["question"], null)
        {
            BranchOutputs = new Dictionary<string, string>(StringComparer.Ordinal) { ["pro"] = "pro", ["con"] = "con" },
        };

        var compiled = Compile(flow, context);

        var group = Assert.Single(compiled.Stages);
        Assert.Equal(ParallelJoin.All, group.Parallel!.Join);
        Assert.Equal([["debate_pro_1", "debate_pro_2"], ["debate_con"]], group.Parallel.Branches.Select(b => b.Select(s => s.Id).ToArray()));
        Assert.Equal("optimist", group.Parallel.Branches[0][0].Agent!.Key);
        Assert.Equal(["question", "pro"], group.Parallel.Branches[0][1].Inputs);
        Assert.Equal(["debate", "debate_pro_1", "debate_pro_2", "debate_con"], compiled.Statuses.Select(s => s.Name));
        AssertValidInPipeline(compiled);
    }

    [Fact]
    public void FR458_4_105_a_map_runs_its_agent_over_the_first_inputs_array_then_the_reducer()
    {
        var flow = Flow(UserPackFlowKind.Map, """{"agent":"scorer","over":"items","reducer":"summariser","max_items":50,"max_parallel":4}""");

        var compiled = Compile(flow, new FlowStageContext("score", ["cases"], "verdict"));

        var stage = Assert.Single(compiled.Stages);
        Assert.Equal(("cases.items", "scorer", 50, 4), (stage.Map!.Over, stage.Map.Agent, stage.Map.MaxItems, stage.Map.MaxParallel));
        Assert.Equal("summariser", stage.Reduce!.Agent);
        Assert.Equal(["scorer", "summariser"], stage.Agents.Select(b => b.Key));
        AssertValidInPipeline(compiled);
    }

    [Fact]
    public void FR458_4_105_a_map_without_limits_caps_items_at_200_and_parallelism_at_8()
    {
        var compiled = Compile(Flow(UserPackFlowKind.Map, """{"agent":"scorer"}"""), new FlowStageContext("score", ["cases"], "verdict"));

        var map = Assert.Single(compiled.Stages).Map!;
        Assert.Equal(("cases", 200, 8), (map.Over, map.MaxItems, map.MaxParallel));
        Assert.Null(compiled.Stages[0].Reduce);
    }

    [Theory]
    [InlineData("\"gate\"", null)]
    [InlineData("""{"agent":"judge"}""", "judge")]
    public void FR458_4_105_variants_draft_n_and_select_by_gate_or_agent(string select, string? judge)
    {
        var flow = Flow(UserPackFlowKind.Variants, $$"""{"agent":"optimist","count":3,"select":{{select}}}""");

        var compiled = Compile(flow, new FlowStageContext("headline", ["question"], "opinion"));

        var stage = Assert.Single(compiled.Stages);
        Assert.Equal(("optimist", 3, judge), (stage.Agent!.Key, stage.Variants!.Count, stage.Variants.SelectAgent));
        Assert.Equal(judge is null ? [] : [judge], stage.Agents.Select(b => b.Key));
        AssertValidInPipeline(compiled);
    }

    [Fact]
    public void FR458_an_ensemble_without_a_branch_output_and_a_flow_naming_an_unknown_agent_dont_compile()
    {
        var ensemble = Flow(UserPackFlowKind.Ensemble, """{"agents":["optimist","pessimist"],"aggregator":"judge"}""");
        var unknown = Flow(UserPackFlowKind.Ensemble, """{"agents":["optimist","ghost"],"aggregator":"judge"}""");

        var noBranch = FlowCompiler.Compile(ensemble, new FlowStageContext("review", ["question"], "verdict"), Agents);
        var ghost = FlowCompiler.Compile(unknown, new FlowStageContext("review", ["question"], "verdict") { BranchOutput = "opinion" }, Agents);

        Assert.Equal([(FlowCompiler.FlowCode, "flow.branchOutput")], noBranch.Errors.Select(e => (e.Code, e.Path)));
        Assert.Empty(noBranch.Stages);
        Assert.Equal([(FlowCompiler.FlowCode, "flow.config.agents[1]")], ghost.Errors.Select(e => (e.Code, e.Path)));
    }

    private static FlowCompilation Compile(UserPackFlow flow, FlowStageContext context)
    {
        var compiled = FlowCompiler.Compile(flow, context, Agents);
        Assert.True(compiled.IsValid, string.Join("; ", compiled.Errors));
        return compiled;
    }

    /// <summary>The flow's stages ahead of <c>done</c> in <see cref="BaseYaml"/>, compiled as a user pack pipeline.</summary>
    private static void AssertValidInPipeline(FlowCompilation compiled)
    {
        var baseline = UserPackFixture.Parse(BaseYaml);
        var definition = baseline with
        {
            Start = [compiled.EntryStageId!],
            Statuses = [.. compiled.Statuses, .. baseline.Statuses],
            Stages = [.. compiled.Stages, .. baseline.Stages],
        };
        var content = new UserPackContent
        {
            Agents = Agents,
            Artifacts = Templates,
            Pipelines = [new UserPackPipeline("panel", "Panel", UserPackPipelineMode.Yaml, null, DefinitionHash.CanonicalJson(definition))],
        };

        var result = UserPackCompiler.Compile(content, null, UserPackFixture.Official);

        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics));
    }

    private static UserPackFlow Flow(UserPackFlowKind kind, string config) => new("panel", "Panel", kind, config);

    private static UserPackArtifactTemplate Template(string key, UserPackArtifactFormat format, bool input = false) =>
        new(key, key, format, null, null, ArtifactApproval.AutoLock, CascadeMode.None, input, ArtifactScope.Run);
}

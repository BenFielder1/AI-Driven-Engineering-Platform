using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-458, §4.105 (1.0.0 M90): a flow's settings per kind, naming only the pack's agents, within the user-pack
/// limits; every problem is VALIDATION naming its field under <c>config</c>.</summary>
public sealed class FlowConfigTests
{
    private static readonly string[] PackAgents = ["a1", "a2", "a3", "judge"];

    [Theory]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"},{"agent":"a2","role":"guest"}],"opener":"host","max_turns":40,"stop":{"phrase":"bye"}}""")]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"},{"agent":"a2","role":"guest"}],"opener":"guest"}""")]
    [InlineData(UserPackFlowKind.Debate, """{"branches":[{"name":"pro","agents":["a1"]},{"name":"con","agents":["a2","a3"]}]}""")]
    [InlineData(UserPackFlowKind.Ensemble, """{"agents":["a1","a2","a3"],"aggregator":"judge"}""")]
    [InlineData(UserPackFlowKind.Map, """{"agent":"a1","over":"data.rows","reducer":"a2","max_items":200,"max_parallel":8}""")]
    [InlineData(UserPackFlowKind.Map, """{"agent":"a1"}""")]
    [InlineData(UserPackFlowKind.Variants, """{"agent":"a1","count":5,"select":"gate"}""")]
    [InlineData(UserPackFlowKind.Variants, """{"agent":"a1","count":2,"select":{"agent":"judge"}}""")]
    public void FR458_valid_settings_of_each_kind_read(UserPackFlowKind kind, string config)
    {
        var result = UserPackFlows.Parse(kind, config, PackAgents);

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}: {e.Message}")));
    }

    [Theory]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"},{"agent":"a2","role":"guest"}],"opener":"host","max_turns":41}""", "config.max_turns")]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"}],"opener":"host"}""", "config.participants")]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"},{"agent":"a2","role":"host"}],"opener":"host"}""", "config.participants[1].role")]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"},{"agent":"a2","role":"guest"}],"opener":"chair"}""", "config.opener")]
    [InlineData(UserPackFlowKind.Conversation, """{"participants":[{"agent":"a1","role":"host"},{"agent":"a2","role":"guest"}],"opener":"host","stop":{"phrase":""}}""", "config.stop.phrase")]
    [InlineData(UserPackFlowKind.Debate, """{"branches":[{"name":"pro","agents":["a1"]}]}""", "config.branches")]
    [InlineData(UserPackFlowKind.Debate, """{"branches":[{"name":"Pro","agents":["a1"]},{"name":"con","agents":["a2"]}]}""", "config.branches[0].name")]
    [InlineData(UserPackFlowKind.Ensemble, """{"agents":["a1"],"aggregator":"judge"}""", "config.agents")]
    [InlineData(UserPackFlowKind.Ensemble, """{"agents":["a1","a2"]}""", "config.aggregator")]
    [InlineData(UserPackFlowKind.Ensemble, """{"agents":["a1","ghost"],"aggregator":"judge"}""", "config.agents[1]")]
    [InlineData(UserPackFlowKind.Ensemble, """{"agents":["a1","a2"],"aggregator":"a1"}""", "config")]
    [InlineData(UserPackFlowKind.Map, """{"agent":"a1","max_items":201}""", "config.max_items")]
    [InlineData(UserPackFlowKind.Map, """{"agent":"a1","max_parallel":9}""", "config.max_parallel")]
    [InlineData(UserPackFlowKind.Map, """{"agent":"a1","over":"rows[0]"}""", "config.over")]
    [InlineData(UserPackFlowKind.Map, """{"over":"rows"}""", "config.agent")]
    [InlineData(UserPackFlowKind.Variants, """{"agent":"a1","count":6,"select":"gate"}""", "config.count")]
    [InlineData(UserPackFlowKind.Variants, """{"agent":"a1","count":2,"select":"vote"}""", "config.select")]
    [InlineData(UserPackFlowKind.Variants, """{"agent":"a1","count":2,"select":"gate","extra":1}""", "config.extra")]
    public void FR458_an_invalid_setting_is_VALIDATION_naming_its_field(UserPackFlowKind kind, string config, string field)
    {
        var result = UserPackFlows.Parse(kind, config, PackAgents);

        Assert.False(result.IsValid);
        Assert.Null(result.Config);
        Assert.All(result.Errors, e => Assert.Equal(EngineErrorCodes.Validation, e.Code));
        Assert.Contains(field, result.Errors.Select(e => e.Field));
    }

    [Fact]
    public void FR458_settings_that_arent_an_object_are_VALIDATION_on_config()
    {
        var result = UserPackFlows.Parse(UserPackFlowKind.Ensemble, "[1]", PackAgents);

        Assert.Equal(["config"], result.Errors.Select(e => e.Field));
    }

    [Fact]
    public void FR458_4_103_the_flows_using_an_agent_are_listed_by_key()
    {
        var content = new UserPackContent
        {
            Flows =
            [
                new UserPackFlow("panel", "Panel", UserPackFlowKind.Ensemble, """{"agents":["a1","a2"],"aggregator":"judge"}"""),
                new UserPackFlow("chat", "Chat", UserPackFlowKind.Conversation, """{"participants":[{"agent":"judge","role":"x"},{"agent":"a3","role":"y"}],"opener":"x"}"""),
                new UserPackFlow("broken", "Broken", UserPackFlowKind.Map, "{}"),
            ],
        };

        Assert.Equal(["chat", "panel"], UserPackFlows.FlowsUsing(content, "judge"));
        Assert.Equal(["panel"], UserPackFlows.FlowsUsing(content, "a1"));
        Assert.Empty(UserPackFlows.FlowsUsing(content, "a9"));
    }
}

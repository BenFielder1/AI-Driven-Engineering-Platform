using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.CanvasFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-467 (1.0.0): the pack readiness checklist.</summary>
public sealed class UserPackReadinessTests
{
    /// <summary>One node naming an agent the pack lacks, with no success edge: two errors.</summary>
    private const string Broken = """{ "nodes": [{ "id": "solo", "type": "agent", "data": { "agent": "ghost" } }], "edges": [] }""";

    private static readonly UserPackAgent Critic = UserPackFixture.Editor with { Key = "critic", Title = "Critic" };

    private static UserPackContent AcceptancePack => WithTool with
    {
        Agents = [.. WithTool.Agents, Critic],
        Pipelines = [Pipeline(), new UserPackPipeline("broken", "Broken", UserPackPipelineMode.Canvas, Broken, null)],
    };

    [Fact]
    public void FR467_a_valid_pipeline_one_with_two_errors_an_unused_agent_and_a_token_with_no_value_cant_be_published()
    {
        var readiness = UserPackReadiness.Of(AcceptancePack, [], UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.Equal([("broken", 2), (PipelineKey, 0)], readiness.Pipelines.Select(p => (p.Key, p.Errors)));
        Assert.All(readiness.Pipelines, p => Assert.Equal(0, p.Warnings));
        Assert.Equal([new PackComponentRef(PackComponentKind.Agent, "critic")], readiness.UnusedComponents);
        Assert.Equal(["TOKEN"], readiness.MissingSecrets);
        Assert.False(readiness.CanPublish);
        Assert.True(readiness.CanRun);
    }

    [Fact]
    public void FR467_a_valid_pack_with_its_secrets_set_can_run_and_be_published()
    {
        var secrets = new[] { new PackSecretState("TOKEN", true, ["api.acme.test"]) };

        var readiness = UserPackReadiness.Of(WithTool, secrets, UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.Empty(readiness.UnusedComponents);
        Assert.Empty(readiness.MissingSecrets);
        Assert.Empty(readiness.UnconfirmedSecretHosts);
        Assert.True(readiness.CanRun);
        Assert.True(readiness.CanPublish);
    }

    [Fact]
    public void FR467_a_secret_whose_tool_host_isnt_confirmed_is_listed_and_one_with_no_value_can_still_run()
    {
        var unconfirmed = UserPackReadiness.Of(WithTool, [new PackSecretState("TOKEN", true, [])], UserPackFixture.Official, TestContext.Current.CancellationToken);
        var unset = UserPackReadiness.Of(WithTool, [new PackSecretState("TOKEN", false, [])], UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.Equal(["api.acme.test"], Assert.Single(unconfirmed.UnconfirmedSecretHosts).Hosts);
        Assert.Equal((true, false), (unset.CanRun, unset.CanPublish));
    }

    [Fact]
    public void FR467_a_pack_with_no_pipelines_cant_run_and_its_components_are_unused()
    {
        var readiness = UserPackReadiness.Of(WithTool with { Pipelines = [] }, [], UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.False(readiness.CanRun);
        Assert.Equal(["editor", "writer", "brief", "post_draft", "lookup"], readiness.UnusedComponents.Select(c => c.Key));
    }

    [Fact]
    public void FR467_publishing_needs_every_pipeline_valid_even_though_the_snapshot_of_the_valid_ones_can_run()
    {
        var acceptance = UserPackCompiler.Compile(AcceptancePack, null, UserPackFixture.Official, TestContext.Current.CancellationToken);
        var valid = UserPackCompiler.Compile(WithTool, null, UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.True(acceptance.CanRun);
        Assert.NotNull(acceptance.Snapshot);
        Assert.False(acceptance.IsValid);
        Assert.False(acceptance.CanPublish(missingSecrets: 0));
        Assert.Equal((true, false), (valid.CanPublish(missingSecrets: 0), valid.CanPublish(missingSecrets: 1)));
    }
}

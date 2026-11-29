using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// D-0.9.0-13 (0.9.0): the <c>fixture-handler-output</c> pack: handler <c>tally</c> (JSON output, schema-checked, read by
/// its own veto) → handler <c>report</c> (Markdown output, approval required) → gate <c>approve</c> (approves the report)
/// → handler <c>close</c> (no output). The integration tests' copy drives it (HandlerOutputTests).
/// </summary>
public sealed class HandlerOutputPack : IPipelinePack
{
    public const string PipelineId = "fixture-handler-output";
    public const string TallyHandler = "fixture-handler-output.tally";
    public const string ReportHandler = "fixture-handler-output.report";
    public const string CloseHandler = "fixture-handler-output.close";
    public const string TallyLimitGuard = "fixture-handler-output.tally-limit";

    public string Id => PipelineId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", Fixtures.Read(PipelineId + ".pipeline.yaml"));
        registry.AddSchema("brief.schema.json", Fixtures.Read("brief.schema.json"));
        registry.AddSchema("tally.schema.json", Fixtures.Read("tally.schema.json"));
        registry.AddStageHandler(TallyHandler);
        registry.AddStageHandler(ReportHandler);
        registry.AddStageHandler(CloseHandler);
        registry.AddGuard(TallyLimitGuard);
    }
}

/// <summary>D-0.9.0-13: the fixture uses only 0.8.0 definition fields (a handler stage with <c>output</c> was already
/// valid), so it registers as is and the store needs no new field or hash change.</summary>
public class HandlerOutputDefinitionTests
{
    [Fact]
    public void D_0_9_0_13_handler_stages_with_an_output_validate_and_register_engine_controlled()
    {
        var registry = new PipelineRegistry([new HandlerOutputPack()], [], Array.Empty<JobHandlerRegistration>());

        Assert.Empty(registry.Definitions.SelectMany(d => d.Errors).Select(e => e.ToString()));
        Assert.True(registry.TryGet(HandlerOutputPack.PipelineId, out var loaded));
        Assert.Equal(RunControl.Engine, registry.RunControlOf(HandlerOutputPack.PipelineId));
        var stages = loaded.Definition!.Stages.ToDictionary(s => s.Id);
        Assert.Equal((StageKind.Code, "tally"), (stages["tally"].Kind, stages["tally"].Output));
        Assert.Equal((StageKind.Code, "report"), (stages["report"].Kind, stages["report"].Output));
        Assert.Equal((StageKind.Code, (string?)null), (stages["close"].Kind, stages["close"].Output));
        Assert.Equal("report", stages["approve"].Gate!.Approves);
        Assert.Equal(ArtifactApproval.AutoLock, loaded.Definition.FindArtifact("tally")!.Approval);
        Assert.Equal(ArtifactApproval.Required, loaded.Definition.FindArtifact("report")!.Approval);
        Assert.Equal("report", stages["approve"].OnReject!.To);
    }

    /// <summary>D-0.9.0-13: a handler output version's id is derived from its stage execution and key, so a redelivery of
    /// the same entry finds the version it stored, and a re-entry (a new execution) stores its own, whatever the clock.</summary>
    [Fact]
    public void D_0_9_0_13_the_output_version_id_is_derived_from_the_execution_and_the_key()
    {
        var execution = Guid.CreateVersion7();
        var id = Tevrin.Engine.Runtime.Runs.EngineRunDriver.OutputVersionId(execution, "tally");

        Assert.Equal(id, Tevrin.Engine.Runtime.Runs.EngineRunDriver.OutputVersionId(execution, "tally"));
        Assert.NotEqual(id, Tevrin.Engine.Runtime.Runs.EngineRunDriver.OutputVersionId(execution, "report"));
        Assert.NotEqual(id, Tevrin.Engine.Runtime.Runs.EngineRunDriver.OutputVersionId(Guid.CreateVersion7(), "tally"));
        Assert.NotEqual(execution, id);
    }
}

using Tevrin.Engine.Api;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>FR-405, §7 (0.9.0, M79b): the gate's <c>description</c> reaches the definition's stage gate, the run's gate
/// and the gate inbox item, so the UI shows the definition's copy rather than its own.</summary>
public class GateDescriptionDtoTests
{
    private const string Copy = "Tevrin publishes nothing: you publish it yourself.";

    private static PipelineDefinition Described() =>
        PipelineDefinitionLoader.Parse(Edit(
            "gate: { type: report_approval, modes: [strict], approves: report }",
            $"gate: {{ type: report_approval, modes: [strict], approves: report, description: \"{Copy}\" }}")).Definition!;

    private static ApprovalGate Pending(string type) =>
        new() { ProjectId = Guid.CreateVersion7(), Type = type, CreatedAt = DateTimeOffset.UnixEpoch };

    [Fact]
    public void FR405_the_definition_stage_gate_carries_the_description()
    {
        var dto = PipelineDtoMapper.ToDefinitionDto(Described(), "abc123", "fixture");

        Assert.Equal(Copy, dto.Stages.Single(s => s.Gate is not null).Gate!.Description);
    }

    [Fact]
    public void FR405_a_stage_gate_without_a_description_has_none()
    {
        var dto = PipelineDtoMapper.ToDefinitionDto(Fixtures.Load("fixture-review.pipeline.yaml"), "abc123", "fixture");

        Assert.Null(dto.Stages.Single(s => s.Gate is not null).Gate!.Description);
    }

    [Fact]
    public void FR405_the_run_gate_and_its_inbox_item_carry_the_description()
    {
        var runId = Guid.CreateVersion7();
        var gate = PipelineDtoMapper.ToGateDto(Pending("report_approval"), runId, Described(), "report", 1);
        var item = PipelineGateInbox.ToItem(
            gate,
            new Dictionary<Guid, InboxProject> { [gate.ProjectId] = new("Mine", ProjectKind.Engine) },
            new Dictionary<Guid, (string Id, string Title)> { [runId] = ("minimal", "Minimal") },
            new HashSet<Guid> { gate.ProjectId });

        Assert.Equal(Copy, gate.Description);
        Assert.Equal(Copy, item.Gate.Description);
    }

    [Fact]
    public void FR405_a_gate_no_stage_declares_or_without_copy_has_no_description()
    {
        var runId = Guid.CreateVersion7();

        Assert.Null(PipelineDtoMapper.ToGateDto(Pending("escalation"), runId, Described(), null, null).Description);
        Assert.Null(PipelineDtoMapper.ToGateDto(Pending("report_approval"), runId, null, null, null).Description);
        Assert.Null(PipelineDtoMapper.ToGateDto(Pending("report_approval"), runId, Fixtures.Load("fixture-review.pipeline.yaml"), null, null).Description);
    }

    [Fact]
    public void FR405_a_payload_set_with_with_keeps_the_description()
    {
        var gate = PipelineDtoMapper.ToGateDto(Pending("report_approval"), Guid.CreateVersion7(), Described(), null, null) with { Payload = null };

        Assert.Equal(Copy, gate.Description);
    }
}

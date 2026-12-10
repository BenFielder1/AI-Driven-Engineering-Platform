using Tevrin.Api.Features.Live;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Gates;

namespace Tevrin.UnitTests.Live;

/// <summary>FR-500, FR-360, §8: the <c>gateUpdated</c> live message of an app's workspace carries no pack content.</summary>
public sealed class GateLiveRedactionTests
{
    private static PipelineGateDto ExternalGate() =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "external_action", "Send to the CRM", "draft", GateStatus.Pending,
            null, null, null, DateTimeOffset.UnixEpoch, null, null, null, null, null, false)
        {
            Payload = new PipelineGatePayloadDto
            {
                Kind = PipelineGatePayloadDto.ExternalHandlerKind,
                Stage = "draft",
                Handler = "crm.submit",
                Payload = """{"crmTicket":"acme"}""",
            },
        };

    [Fact]
    public void FR500_FR360_gateUpdated_in_an_app_workspace_has_no_handler_or_request_body()
    {
        var gate = ExternalGate();

        var shown = PipelineLivePublisher.ForGroup(gate, appWorkspace: true);

        Assert.Equal(gate.Id, shown.Id);
        Assert.Equal(GateStatus.Pending, shown.Status);
        Assert.Equal(PipelineGatePayloadDto.ExternalHandlerKind, shown.Payload!.Kind);
        Assert.Null(shown.Payload.Handler);
        Assert.Null(shown.Payload.Payload);
    }

    [Fact]
    public void FR302_gateUpdated_outside_an_app_workspace_is_the_whole_gate()
    {
        var gate = ExternalGate();

        Assert.Same(gate, PipelineLivePublisher.ForGroup(gate, appWorkspace: false));
    }
}

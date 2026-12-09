using Tevrin.ConsumerApi.Runs;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Gates;

namespace Tevrin.UnitTests.Consumer;

/// <summary>FR-493, FR-494 (1.0.0, M103): an app sees what a gate asks to approve without the pack's request details.</summary>
public sealed class ConsumerGateDtoTests
{
    private static PipelineGateDto Gate(PipelineGatePayloadDto payload) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "external_action", "Send", "send", GateStatus.Pending,
            null, null, null, DateTimeOffset.UnixEpoch, null, null, null, null, null, false)
        { Payload = payload };

    [Fact]
    public void FR493_an_external_handlers_gate_hides_the_handler_and_the_request_body_it_would_send()
    {
        var shown = ConsumerGateDto.From(Gate(new PipelineGatePayloadDto
        {
            Kind = PipelineGatePayloadDto.ExternalHandlerKind,
            Handler = "acme.post",
            Stage = "send",
            Payload = "{\"url\":\"https://hooks.acme.test/x\",\"token\":\"[redacted]\"}",
        }));

        Assert.Equal((PipelineGatePayloadDto.ExternalHandlerKind, "send"), (shown.Payload!.Kind, shown.Payload.Stage));
        Assert.Null(shown.Payload.Handler);
        Assert.Null(shown.Payload.Payload);
    }

    [Fact]
    public void FR493_a_tool_calls_gate_hides_its_arguments_and_keeps_the_tool_and_reason()
    {
        var shown = ConsumerGateDto.From(Gate(new PipelineGatePayloadDto
        {
            Kind = PipelineGatePayloadDto.ToolCallKind,
            Tool = "search",
            Arguments = "{\"q\":\"x\"}",
            Reason = "Needs data",
        }));

        Assert.Equal(("search", "Needs data", null), (shown.Payload!.Tool, shown.Payload.Reason, shown.Payload.Arguments));
    }
}

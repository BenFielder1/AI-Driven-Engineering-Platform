using System.Text;
using Tevrin.Platform.Domain.Live;

namespace Tevrin.UnitTests.Live;

/// <summary>FR-499 (1.0.0, M103): the <c>NOTIFY tevrin_live</c> payload: ids only, every payload under 1 KB.</summary>
public sealed class LiveRelayMessagesTests
{
    private static readonly Guid Project = Guid.Parse("0193c5a0-0000-7000-8000-000000000001");

    [Fact]
    public void FR499_a_payload_carries_the_project_and_event_ids_only_and_round_trips()
    {
        var events = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        var payload = Assert.Single(LiveRelayMessages.Format(Project, events));

        Assert.StartsWith("{\"p\":\"0193c5a0-0000-7000-8000-000000000001\",\"e\":[", payload, StringComparison.Ordinal);
        var parsed = LiveRelayMessages.Parse(payload)!;
        Assert.Equal(Project, parsed.ProjectId);
        Assert.Equal(events, parsed.EventIds);
    }

    [Fact]
    public void FR499_a_full_payload_is_under_1_kb_and_a_bigger_batch_is_split()
    {
        var events = Enumerable.Range(0, 45).Select(_ => Guid.CreateVersion7()).ToList();
        var payloads = LiveRelayMessages.Format(Project, events);

        Assert.Equal(3, payloads.Count);
        Assert.All(payloads, p => Assert.True(Encoding.UTF8.GetByteCount(p) < LiveRelayMessages.MaxPayloadBytes));
        Assert.Equal(events, payloads.SelectMany(p => LiveRelayMessages.Parse(p)!.EventIds));
    }

    [Fact]
    public void FR499_more_ids_than_fit_in_one_payload_are_refused()
    {
        var events = Enumerable.Range(0, LiveRelayMessages.MaxEventsPerPayload + 1).Select(_ => Guid.CreateVersion7()).ToList();
        Assert.Throws<ArgumentException>(() => LiveRelayMessages.Format(new LiveRelayMessage(Project, events)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"p\":\"x\",\"e\":[]}")]
    [InlineData("{\"p\":\"0193c5a0-0000-7000-8000-000000000001\",\"e\":[]}")]
    [InlineData("{\"p\":\"0193c5a0-0000-7000-8000-000000000001\",\"e\":[1]}")]
    [InlineData("{\"p\":\"0193c5a0-0000-7000-8000-000000000001\"}")]
    public void FR499_anything_else_on_the_channel_is_ignored(string? payload) =>
        Assert.Null(LiveRelayMessages.Parse(payload));
}

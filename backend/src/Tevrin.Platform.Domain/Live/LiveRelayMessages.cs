using System.Text;
using System.Text.Json;

namespace Tevrin.Platform.Domain.Live;

/// <summary>FR-499: one relayed batch: a project and the ids of its committed audit events (never their content).</summary>
public sealed record LiveRelayMessage(Guid ProjectId, IReadOnlyList<Guid> EventIds);

/// <summary>
/// FR-499 (1.0.0, M103): the payload of PostgreSQL <c>NOTIFY tevrin_live</c>, pure. A host other than <c>api</c> (the
/// consumer API) publishes each committed project event batch as <c>{"p":"&lt;project id&gt;","e":["&lt;event id&gt;",…]}</c>:
/// ids only, each payload under <see cref="MaxPayloadBytes"/> (a batch with more ids becomes several payloads). <c>api</c>
/// listens, reads the events by id and relays them to its SignalR groups as if it had written them. No broker (§10 D1).
/// </summary>
public static class LiveRelayMessages
{
    /// <summary>The channel both sides use.</summary>
    public const string Channel = "tevrin_live";

    /// <summary>FR-499: every payload is under 1 KB (PostgreSQL allows 8,000 bytes).</summary>
    public const int MaxPayloadBytes = 1024;

    /// <summary>How many event ids fit in one payload: a project id and 20 event ids are 39 + 20 × 39 bytes of JSON.</summary>
    public const int MaxEventsPerPayload = 20;

    /// <summary>The payloads of one project's batch (at most <see cref="MaxEventsPerPayload"/> ids each, in order).</summary>
    public static IReadOnlyList<string> Format(Guid projectId, IReadOnlyList<Guid> eventIds)
    {
        ArgumentNullException.ThrowIfNull(eventIds);
        return [.. eventIds.Chunk(MaxEventsPerPayload).Select(chunk => Format(new LiveRelayMessage(projectId, chunk)))];
    }

    /// <summary>One payload. Throws for no ids or more than <see cref="MaxEventsPerPayload"/> (it would near 1 KB).</summary>
    public static string Format(LiveRelayMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.EventIds.Count is 0 or > MaxEventsPerPayload)
        {
            throw new ArgumentException($"A live relay payload carries 1 to {MaxEventsPerPayload} event ids.", nameof(message));
        }

        var builder = new StringBuilder("{\"p\":\"").Append(message.ProjectId.ToString("D")).Append("\",\"e\":[");
        for (var i = 0; i < message.EventIds.Count; i++)
        {
            builder.Append(i == 0 ? "\"" : ",\"").Append(message.EventIds[i].ToString("D")).Append('"');
        }

        var payload = builder.Append("]}").ToString();
        return Encoding.UTF8.GetByteCount(payload) < MaxPayloadBytes
            ? payload
            : throw new ArgumentException($"A live relay payload must be under {MaxPayloadBytes} bytes.", nameof(message));
    }

    /// <summary>The message in a payload, or <c>null</c> when it isn't one (anything else on the channel is ignored).</summary>
    public static LiveRelayMessage? Parse(string? payload)
    {
        if (string.IsNullOrEmpty(payload) || Encoding.UTF8.GetByteCount(payload) >= MaxPayloadBytes)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("p", out var project) || project.ValueKind != JsonValueKind.String || !project.TryGetGuid(out var projectId)
                || !root.TryGetProperty("e", out var events) || events.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var ids = new List<Guid>();
            foreach (var item in events.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || !item.TryGetGuid(out var id))
                {
                    return null;
                }

                ids.Add(id);
            }

            return ids.Count is 0 or > MaxEventsPerPayload ? null : new LiveRelayMessage(projectId, ids);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

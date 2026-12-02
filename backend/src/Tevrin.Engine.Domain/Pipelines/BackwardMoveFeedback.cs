using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Agents;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>What moved a run back into a stage (FR-393): a <c>route</c> or a veto's <c>on_veto: { to }</c>.</summary>
public enum BackwardCause
{
    Route = 0,
    Veto = 1,
}

/// <summary>
/// FR-393, §4.87 (0.9.0): the feedback the agent of a stage re-entered by a backward move gets on its next attempt, as
/// D-0.9.0-9 gives a gate rejection's comment (<see cref="GateRejectionFeedback"/>). One block: the first line names the
/// cause (<c>Sent back by &lt;stage&gt; (route)</c> or <c>Vetoed at &lt;stage&gt;</c>), then the reason: the routing
/// output's <c>route_reason</c>, or the veto findings one per line. A route with no reason gives
/// <c>Sent back by &lt;stage&gt; with no reason.</c> Secret-redacted. Pure.
/// </summary>
public static class BackwardMoveFeedback
{
    /// <summary>The routing output's optional top-level reason field.</summary>
    public const string RouteReasonField = "route_reason";

    /// <summary>The longest <c>route_reason</c> used (longer ones are cut, on a character boundary).</summary>
    public const int MaxRouteReasonLength = 4000;

    /// <summary>
    /// The cause of re-entering <paramref name="reentered"/> from <paramref name="from"/>: a veto when the stage left was
    /// vetoed and its <c>on_veto.to</c> is the re-entered stage, a route when the stage left routes to it, else <c>null</c>.
    /// </summary>
    public static BackwardCause? CauseOf(StageDefinition from, string reentered, bool vetoed)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(reentered);
        if (vetoed)
        {
            return string.Equals(from.OnVeto?.To, reentered, StringComparison.Ordinal) ? BackwardCause.Veto : null;
        }

        return from.Routes.Contains(reentered, StringComparer.Ordinal) ? BackwardCause.Route : null;
    }

    /// <summary>
    /// FR-393: the <c>route_reason</c> of a routing output: a JSON object's top-level string, trimmed and cut to
    /// <see cref="MaxRouteReasonLength"/>; <c>null</c> when there is none, it's blank, or the output isn't a JSON object.
    /// </summary>
    public static string? ReadRouteReason(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(content);
        }
        catch (JsonException)
        {
            return null;
        }

        if (root is not JsonObject json
            || !json.TryGetPropertyValue(RouteReasonField, out var value)
            || value is not JsonValue v
            || !v.TryGetValue<string>(out var reason)
            || string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var trimmed = reason.Trim();
        if (trimmed.Length <= MaxRouteReasonLength)
        {
            return trimmed;
        }

        var cut = MaxRouteReasonLength;
        if (char.IsHighSurrogate(trimmed[cut - 1]))
        {
            cut--;
        }

        return trimmed[..cut];
    }

    /// <summary>§4.87: the feedback for a route back from <paramref name="stageId"/> with <paramref name="reason"/>.</summary>
    public static string OfRoute(string stageId, string? reason)
    {
        ArgumentNullException.ThrowIfNull(stageId);
        return string.IsNullOrWhiteSpace(reason)
            ? $"Sent back by {stageId} with no reason."
            : $"Sent back by {stageId} (route)\n{SecretRedaction.Redact(reason.Trim())}";
    }

    /// <summary>§4.87: the feedback for a veto at <paramref name="stageId"/>: its findings one per line (blank ones skipped).</summary>
    public static string OfVeto(string stageId, IEnumerable<string?> findings)
    {
        ArgumentNullException.ThrowIfNull(stageId);
        ArgumentNullException.ThrowIfNull(findings);
        var lines = findings.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => SecretRedaction.Redact(f!.Trim()));
        return string.Join('\n', [$"Vetoed at {stageId}", .. lines]);
    }

    /// <summary>The findings a stage execution stored (<c>veto_findings</c>, a JSON array of strings); none when unreadable.</summary>
    public static IReadOnlyList<string> StoredFindings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string?>>(json) is { } list ? [.. list.OfType<string>()] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

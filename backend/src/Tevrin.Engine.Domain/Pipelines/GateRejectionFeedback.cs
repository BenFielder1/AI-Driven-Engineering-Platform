using Tevrin.Engine.Domain.Agents;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// D-0.9.0-9 (0.9.0): the feedback a gate rejection gives the agent stage its <c>on_reject</c> re-enters. When an
/// engine-run entry gate is rejected and the run re-enters <c>on_reject.to</c>, that stage's agent gets the reviewer's
/// comment as feedback on its next attempt (<c>{{FEEDBACK?}}</c>, the path validation retries use), labelled as the
/// gate's rejection and secret-redacted. An empty or missing comment gives no feedback. Pure.
/// </summary>
public static class GateRejectionFeedback
{
    /// <summary>The label line before the comment.</summary>
    public static string Label(string gateType) => $"The reviewer rejected the {gateType} gate:";

    /// <summary>The gate types whose rejection re-enters <paramref name="stageId"/> (their stage's <c>on_reject.to</c>).</summary>
    public static IReadOnlyList<string> GatesReentering(PipelineDefinition definition, string stageId)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(stageId);
        return [.. definition.Stages
            .Where(s => s.Gate is not null && s.OnReject is { } reject && string.Equals(reject.To, stageId, StringComparison.Ordinal))
            .Select(s => s.Gate!.Type)
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The feedback for a rejection of <paramref name="gateType"/> with <paramref name="comment"/>, or <c>null</c>
    /// when the comment is empty or missing.</summary>
    public static string? Of(string gateType, string? comment)
    {
        ArgumentNullException.ThrowIfNull(gateType);
        if (string.IsNullOrWhiteSpace(comment))
        {
            return null;
        }

        return $"{Label(gateType)}\n{SecretRedaction.Redact(comment.Trim())}";
    }
}

using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-373 (0.9.0): one declared outcome of a pipeline, <c>outcomes: [{ metric, title, kind, target: { stage },
/// prediction?: { artifact, path } }]</c>. <see cref="Kind"/> is <c>null</c> only when the parser couldn't read it (the
/// parser reports it).
/// </summary>
public sealed record OutcomeDefinition(string Metric, string Title, OutcomeScoreKind? Kind, string TargetStage)
{
    /// <summary>Where the predicted probability is read from (required for <c>probability_brier</c>, refused for
    /// <c>number</c>).</summary>
    public OutcomePredictionDefinition? Prediction { get; init; }
}

/// <summary>FR-373: <c>prediction: { artifact, path }</c>: the target stage's output and a dot-separated JSON path in it.</summary>
public sealed record OutcomePredictionDefinition(string Artifact, string Path);

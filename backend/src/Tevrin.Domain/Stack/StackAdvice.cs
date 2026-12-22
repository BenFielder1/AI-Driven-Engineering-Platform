namespace Tevrin.Domain.Stack;

/// <summary>FR-642: an option the Stack Advisor names, with its reason (a pick's alternative).</summary>
public sealed record StackAdvicePick(string Option, string Reason);

/// <summary>FR-642: the advisor's answer for one choice: an option (<c>none</c>: the brief doesn't need the layer), why, and up
/// to <see cref="StackAdvisor.MaxAlternatives"/> alternatives, best first.</summary>
public sealed record StackAdviceLayer(string Option, string Reason, IReadOnlyList<StackAdvicePick> Alternatives);

/// <summary>FR-642: a part of the brief no catalog option covers, and what that means for the project.</summary>
public sealed record StackAdviceGap(string Part, string Note);

/// <summary>
/// FR-642, §4.138: the Stack Advisor's checked answer. <see cref="Layers"/> has every choice of
/// <see cref="StackAdvisor.Choices"/>, or none when nothing in the catalog fits (<see cref="Fits"/> false).
/// </summary>
public sealed record StackAdvice
{
    public required bool Fits { get; init; }

    public required string Summary { get; init; }

    public IReadOnlyDictionary<string, StackAdviceLayer> Layers { get; init; } = new Dictionary<string, StackAdviceLayer>(StringComparer.Ordinal);

    /// <summary>The origin model (R10), or <c>null</c> for the rules' default.</summary>
    public string? OriginModel { get; init; }

    public IReadOnlyList<StackAdviceGap> Uncovered { get; init; } = [];

    /// <summary>§4.138 rule 4: how a different stack would avoid a new connection, or <c>null</c>.</summary>
    public string? DifferentStack { get; init; }
}

/// <summary>§4.138 rule 3: a layer's connection. Wire values: <c>connected</c>, <c>needs_connection</c>, <c>not_needed</c>
/// (no platform, or one that needs none, e.g. an external database).</summary>
public enum StackConnectionState
{
    Connected = 0,
    NeedsConnection = 1,
    NotNeeded = 2,
}

/// <summary>
/// FR-643, FR-644: one choice as recommended and stored in the profile: <see cref="Choice"/> is a <see cref="StackChoices"/> id,
/// <see cref="Option"/> the option after §4.138 rule 3, <see cref="Connection"/> set for the host choices only.
/// </summary>
public sealed record StackRecommendedChoice(string Choice, string Option, string Reason, IReadOnlyList<StackAdvicePick> Alternatives, StackConnectionState? Connection = null);

/// <summary>
/// FR-642–FR-645: the recommendation kept in a <c>stack_profile</c>'s block (<see cref="StackProfileDocument.Recommendation"/>),
/// beside the layers it filled in. A user's edit changes the layers, never this.
/// </summary>
public sealed record StackProfileRecommendation
{
    public required bool Fits { get; init; }

    public required string Summary { get; init; }

    public IReadOnlyList<StackRecommendedChoice> Choices { get; init; } = [];

    public IReadOnlyList<StackAdviceGap> Uncovered { get; init; } = [];

    public string? DifferentStack { get; init; }

    /// <summary>The recommended choice <paramref name="id"/>, or <c>null</c>.</summary>
    public StackRecommendedChoice? Choice(string id) => Choices.FirstOrDefault(c => c.Choice == id);
}

using Tevrin.Domain.RepoTools;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Infrastructure.RepoTools;

/// <summary>What a <see cref="RepoToolSession"/> offers beyond the three tools of FR-71 (FR-629–FR-631).</summary>
public sealed record RepoToolSessionOptions
{
    /// <summary>
    /// The tools sent to the model. Default: <see cref="RepoToolDefinitions.Execution"/> with <see cref="Edits"/>, else
    /// <see cref="RepoToolDefinitions.All"/>. It doesn't limit what a call may do: <see cref="Edits"/> does.
    /// </summary>
    public IReadOnlyList<LlmToolDefinition>? Definitions { get; init; }

    /// <summary>FR-630: the files the edit tools may change; <c>null</c> refuses every edit.</summary>
    public RepoEditScope? Edits { get; init; }

    /// <summary>FR-629: a heading or requirement id to its full text (<c>null</c>: there is none). May be called concurrently.</summary>
    public Func<string, string?>? SpecSection { get; init; }

    /// <summary>FR-629: a step number to the step's full text (<c>null</c>: there is none). May be called concurrently.</summary>
    public Func<string, string?>? PlanStep { get; init; }

    /// <summary>
    /// FR-630: what a model without tool support is told after the listing of <see cref="RepoToolSession.FallbackContextAsync"/>,
    /// e.g. to answer with whole files.
    /// </summary>
    public string? FallbackInstruction { get; init; }

    /// <summary>
    /// FR-631: text put at the end of every result, refused ones included, given the calls used up to and including this one
    /// and the calls allowed. It isn't counted as output.
    /// </summary>
    public Func<int, int, string?>? ResultSuffix { get; init; }
}

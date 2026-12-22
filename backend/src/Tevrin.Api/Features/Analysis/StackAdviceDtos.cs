using Tevrin.Domain.Entities;
using Tevrin.Domain.Stack;

namespace Tevrin.Api.Features.Analysis;

/// <summary>
/// FR-644 (1.1.0): the Stack Advisor's recommendation in the latest <c>stack_profile</c>, against the profile's layers and the
/// Owners' connections as they are now (so a connection added since shows). <c>fits</c> false: nothing in the catalog fits the
/// brief; offer choosing the stack (edit the profile). <c>uncovered</c>: parts of the brief no option covers.
/// <c>differentStack</c>: how a different stack would avoid a new connection, only while one is missing.
/// <c>missingConnections</c>: a warning, never a block.
/// </summary>
public sealed record StackAdviceDto(
    bool Fits,
    string Summary,
    IReadOnlyList<StackAdviceLayerDto> Layers,
    IReadOnlyList<StackAdviceGapDto> Uncovered,
    string? DifferentStack,
    IReadOnlyList<StackAdviceProviderDto> MissingConnections);

/// <summary>
/// One layer, in order: <c>frontend</c>, <c>backend</c>, <c>data</c>, <c>vcs</c>, <c>frontendHost</c>, <c>backendHost</c>,
/// <c>databaseHost</c>. <c>option</c>/<c>label</c>: the profile's choice now (<c>none</c> for None, <c>null</c> while undecided);
/// <c>recommendedOption</c>/<c>recommendedLabel</c>: what was recommended (<c>null</c> for <c>vcs</c>, the repository's host, and
/// when nothing fits); <c>changed</c>: a person chose another option. <c>reason</c> is about <c>option</c> (<c>null</c> when it
/// wasn't the advisor's or an alternative). <c>provider</c>: what the choice connects to (<c>null</c> with <c>not_needed</c>).
/// </summary>
public sealed record StackAdviceLayerDto(
    string Layer,
    string LayerLabel,
    string? Option,
    string? Label,
    string? RecommendedOption,
    string? RecommendedLabel,
    bool Changed,
    string? Reason,
    IReadOnlyList<StackAdviceAlternativeDto> Alternatives,
    StackConnectionState Connection,
    StackAdviceProviderDto? Provider);

public sealed record StackAdviceAlternativeDto(string Option, string Label, string Reason);

public sealed record StackAdviceGapDto(string Part, string Note);

/// <summary>A provider to connect: <c>provider</c> is its wire name (<c>vercel</c>, <c>supabase</c>, <c>github</c> …), <c>kind</c>
/// <c>platform</c> (Settings → Platforms) or <c>git</c>.</summary>
public sealed record StackAdviceProviderDto(string Provider, string Label, string Kind);

/// <summary>
/// FR-645: <c>POST /api/projects/:id/analysis/run</c>'s optional body. <c>mode</c> is <c>infer</c> (the Stack Analyst) or
/// <c>recommend</c> (the Stack Advisor); omitted: the version's own (<c>stackSource</c>). It must be the version's:
/// another one is 409 <c>WRONG_PHASE</c>.
/// </summary>
public sealed record RunStackAnalysisRequest
{
    public StackSource? Mode { get; init; }
}

internal static class StackAdviceMapping
{
    public static StackAdviceDto ToDto(StackAdviceView view, StackCatalog catalog) => new(
        view.Fits,
        view.Summary,
        [.. view.Choices.Select(c => ToDto(c, catalog.Choice(c.Choice)))],
        [.. view.Uncovered.Select(g => new StackAdviceGapDto(g.Part, g.Note))],
        view.DifferentStack,
        [.. view.MissingConnections.Select(ToDto)]);

    private static StackAdviceLayerDto ToDto(StackAdviceChoiceView view, StackChoice choice)
    {
        string? Label(string? option) => option is null ? null : choice.Find(option)?.Name ?? option;
        return new StackAdviceLayerDto(
            view.Choice,
            choice.Name,
            view.Option,
            Label(view.Option),
            view.RecommendedOption,
            Label(view.RecommendedOption),
            view.Changed,
            view.Reason,
            [.. view.Alternatives.Select(a => new StackAdviceAlternativeDto(a.Option, Label(a.Option)!, a.Reason))],
            view.Connection,
            view.Provider is { } provider ? ToDto(provider) : null);
    }

    private static StackAdviceProviderDto ToDto(StackConnectionProvider provider) => new(provider.Id, provider.Name, provider.Kind);
}

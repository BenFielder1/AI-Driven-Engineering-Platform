using Tevrin.Domain.Entities;

namespace Tevrin.Domain.Stack;

/// <summary>
/// FR-644: one choice as the Analysis page shows it: what the profile says now (<see cref="Option"/>, <c>null</c> while undecided),
/// what was recommended, whether a person changed it, why, the alternatives, and the connection it needs now.
/// </summary>
public sealed record StackAdviceChoiceView(
    string Choice,
    string? Option,
    string? RecommendedOption,
    bool Changed,
    string? Reason,
    IReadOnlyList<StackAdvicePick> Alternatives,
    StackConnectionState Connection,
    StackConnectionProvider? Provider);

/// <summary>FR-644: the recommendation against the profile and the Owner's connections as they are now.</summary>
public sealed record StackAdviceView(
    bool Fits,
    string Summary,
    IReadOnlyList<StackAdviceChoiceView> Choices,
    IReadOnlyList<StackAdviceGap> Uncovered,
    string? DifferentStack,
    IReadOnlyList<StackConnectionProvider> MissingConnections)
{
    private static readonly string[] Shown =
    [
        StackChoices.Frontend, StackChoices.Backend, StackChoices.Data, StackChoices.Vcs,
        StackChoices.FrontendHost, StackChoices.BackendHost, StackChoices.DatabaseHost,
    ];

    /// <summary>
    /// The view of <paramref name="document"/>, or <c>null</c> without a recommendation or when the version's stack wasn't
    /// recommended (<paramref name="source"/>, FR-645). Connections are read from
    /// <paramref name="connected"/>, not from the stored marks, so a connection added since shows. A repository without a host
    /// (<paramref name="hasRepoHost"/> false) needs no Git connection.
    /// </summary>
    public static StackAdviceView? Of(StackSource? source, StackProfileDocument document, IReadOnlySet<string> connected, bool hasRepoHost)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(connected);
        if (source != StackSource.Recommend || document.Recommendation is not { } recommendation)
        {
            return null;
        }

        var choices = Shown.Select(id => Choice(id, document, recommendation.Choice(id), connected, hasRepoHost)).ToList();
        var missing = choices.Where(c => c.Connection == StackConnectionState.NeedsConnection).Select(c => c.Provider!).Distinct().ToList();
        return new StackAdviceView(
            recommendation.Fits,
            recommendation.Summary,
            choices,
            recommendation.Uncovered,
            missing.Exists(p => p.Kind == StackConnections.PlatformKind) ? recommendation.DifferentStack : null,
            missing);
    }

    private static StackAdviceChoiceView Choice(
        string id, StackProfileDocument document, StackRecommendedChoice? recommended, IReadOnlySet<string> connected, bool hasRepoHost)
    {
        var option = Current(id, document);
        var changed = recommended is not null && option != recommended.Option;
        var needed = id != StackChoices.Vcs || hasRepoHost;
        return new StackAdviceChoiceView(
            id,
            option,
            recommended?.Option,
            changed,
            changed ? recommended!.Alternatives.FirstOrDefault(a => a.Option == option)?.Reason : recommended?.Reason,
            recommended?.Alternatives ?? [],
            needed ? StackConnections.StateOf(id, option, connected) : StackConnectionState.NotNeeded,
            needed ? StackConnections.ProviderOf(id, option) : null);
    }

    private static string? Current(string id, StackProfileDocument document)
    {
        static string? Layer(StackProfileLayer layer) => layer.Status == StackProfileLayerStatus.None ? StackIds.None : layer.Option;
        return id switch
        {
            StackChoices.FrontendHost => document.Hosts.FrontendHost ?? StackIds.None,
            StackChoices.BackendHost => document.Hosts.BackendHost ?? StackIds.None,
            StackChoices.DatabaseHost => document.Hosts.DatabaseHost ?? StackIds.None,
            _ => Layer(document.Layers.Get(id)),
        };
    }
}

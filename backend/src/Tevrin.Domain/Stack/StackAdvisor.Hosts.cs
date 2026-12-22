namespace Tevrin.Domain.Stack;

/// <summary>§4.138 rule 3: the choices after the hosts are settled, the origin model that still fits, and rule 4's sentence.</summary>
public sealed record StackSettlement(IReadOnlyList<StackRecommendedChoice> Choices, string? OriginModel, string? DifferentStack)
{
    public string Option(string choice) => Choices.First(c => c.Choice == choice).Option;
}

public static partial class StackAdvisor
{
    private static readonly string[] HostChoices = [StackChoices.FrontendHost, StackChoices.BackendHost, StackChoices.DatabaseHost];

    /// <summary>
    /// FR-643, §4.138 rule 3: settles each host in turn. Of the options the catalog allows for the chosen stack, one with a valid
    /// connection (<paramref name="connected"/>, provider wire names) wins, the advisor's favourite first (its pick, its
    /// alternatives, then options without a caveat, then catalog order); with none, the advisor's pick stays and is marked
    /// <see cref="StackConnectionState.NeedsConnection"/>. <c>none</c> stays <c>none</c>, a pick that needs no connection stays, and
    /// GitHub Pages is only taken when the advisor named it (a Git connection alone isn't a wish to host there). The frontend,
    /// backend and data never change (rule 4). The settled stack always passes the resolver.
    /// </summary>
    public static StackSettlement Settle(StackAdvice advice, StackCatalog catalog, StackVcsPick vcs, IReadOnlySet<string> connected)
    {
        ArgumentNullException.ThrowIfNull(advice);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(vcs);
        ArgumentNullException.ThrowIfNull(connected);
        var picked = Choices.ToDictionary(id => id, id => (string?)advice.Layers[id].Option, StringComparer.Ordinal);
        var settled = new Dictionary<string, string?>(picked, StringComparer.Ordinal);
        foreach (var id in HostChoices)
        {
            settled[id] = null; // not chosen yet: a later host never affects an earlier one
        }

        foreach (var id in HostChoices)
        {
            settled[id] = Host(id, advice.Layers[id], States(settled, id, catalog, vcs), connected);
        }

        var originModel = OriginModel(settled, advice.OriginModel, catalog, vcs);
        if (!StackCompatibility.Validate(Selection(settled.GetValueOrDefault, originModel, vcs), catalog).IsValid)
        {
            // The advisor's own picks passed the resolver, so they are always a stack to fall back to.
            (settled, originModel) = (picked, advice.OriginModel);
        }

        var choices = Choices.Select(id => Recommended(id, advice.Layers[id], settled[id]!, catalog, connected)).ToList();
        var missing = choices.Where(c => c.Connection == StackConnectionState.NeedsConnection).ToList();
        return new StackSettlement(
            choices,
            originModel,
            missing.Count == 0 ? null : advice.DifferentStack ?? DifferentStack(settled, missing, catalog, vcs, connected));
    }

    private static string Host(string choice, StackAdviceLayer advice, Dictionary<string, StackOptionState> states, IReadOnlySet<string> connected)
    {
        bool Fits(string option) => states[option] is StackOptionState.Allowed or StackOptionState.Caveat;
        if (Fits(advice.Option) && StackConnections.ProviderOf(choice, advice.Option) is null)
        {
            return advice.Option;
        }

        var named = advice.Alternatives.Select(a => a.Option).Prepend(advice.Option).ToList();
        var ranked = named
            .Concat(states.Where(s => s.Value == StackOptionState.Allowed).Select(s => s.Key))
            .Concat(states.Where(s => s.Value == StackOptionState.Caveat).Select(s => s.Key))
            .Distinct(StringComparer.Ordinal)
            .Where(o => o != StackIds.None && Fits(o))
            .ToList();
        return ranked.FirstOrDefault(o => StackConnections.StateOf(choice, o, connected) == StackConnectionState.Connected
                && (named.Contains(o) || StackConnections.ProviderOf(choice, o)!.Kind == StackConnections.PlatformKind))
            ?? (Fits(advice.Option) ? advice.Option : ranked.FirstOrDefault() ?? StackIds.None);
    }

    private static Dictionary<string, StackOptionState> States(Dictionary<string, string?> chosen, string choice, StackCatalog catalog, StackVcsPick vcs) =>
        StackCompatibility.Evaluate(Selection(chosen.GetValueOrDefault, null, vcs), catalog).Value.Choice(choice).Options
            .ToDictionary(o => o.Option, o => o.State, StringComparer.Ordinal);

    /// <summary>The advisor's origin model when the settled hosts still allow it, else the rules' default (R10).</summary>
    private static string? OriginModel(Dictionary<string, string?> settled, string? wanted, StackCatalog catalog, StackVcsPick vcs) =>
        wanted is not null && States(settled, StackChoices.OriginModel, catalog, vcs)[wanted] is StackOptionState.Allowed or StackOptionState.Caveat ? wanted : null;

    private static StackRecommendedChoice Recommended(string choice, StackAdviceLayer advice, string option, StackCatalog catalog, IReadOnlySet<string> connected)
    {
        StackConnectionState? connection = HostChoices.Contains(choice) ? StackConnections.StateOf(choice, option, connected) : null;
        if (option == advice.Option)
        {
            return new StackRecommendedChoice(choice, option, advice.Reason, advice.Alternatives, connection);
        }

        // FR-643: the code changed the host, so the code says why; the advisor's pick becomes the first alternative.
        var options = catalog.Choice(choice);
        var (name, before) = (options.Find(option)?.Name ?? option, options.Find(advice.Option)?.Name ?? advice.Option);
        var why = connection == StackConnectionState.Connected
            ? $"You already have a {StackConnections.ProviderOf(choice, option)!.Name} connection and it can run this stack, so it was chosen over {before}."
            : $"{before} doesn't fit the other hosts, so {name} was chosen.";
        return new StackRecommendedChoice(
            choice,
            option,
            advice.Alternatives.FirstOrDefault(a => a.Option == option) is { } named ? Cut($"{why} {named.Reason}") : why,
            [new StackAdvicePick(advice.Option, advice.Reason), .. advice.Alternatives.Where(a => a.Option != option).Take(MaxAlternatives - 1)],
            connection);
    }

    private static string Cut(string text) => text.Length <= MaxReasonLength ? text : text[..MaxReasonLength];

    /// <summary>
    /// §4.138 rule 4, when the advisor didn't say it: the backends (or Next.js without one) that a connected platform could run
    /// where the chosen backend's host needs a new connection; <c>null</c> when no other stack would help.
    /// </summary>
    private static string? DifferentStack(
        Dictionary<string, string?> settled, List<StackRecommendedChoice> missing, StackCatalog catalog, StackVcsPick vcs, IReadOnlySet<string> connected)
    {
        if (missing.All(m => m.Choice != StackChoices.BackendHost))
        {
            return null;
        }

        var options = new List<(string Stack, string Platform)>();
        void Try(string stack, string frontend, string backend, string hostChoice)
        {
            var chosen = new Dictionary<string, string?>(StringComparer.Ordinal) { [StackChoices.Frontend] = frontend, [StackChoices.Backend] = backend };
            var host = States(chosen, hostChoice, catalog, vcs)
                .Where(s => s.Value is StackOptionState.Allowed or StackOptionState.Caveat)
                .Select(s => StackConnections.ProviderOf(hostChoice, s.Key))
                .FirstOrDefault(p => p is { Kind: StackConnections.PlatformKind } && connected.Contains(p.Id));
            if (host is not null)
            {
                options.Add((stack, host.Name));
            }
        }

        if (settled[StackChoices.Frontend] is not StackIds.None)
        {
            Try($"{catalog.Choice(StackChoices.Frontend).Find(StackIds.NextJs)?.Name} without a separate backend", StackIds.NextJs, StackIds.None, StackChoices.FrontendHost);
        }

        foreach (var backend in catalog.Choice(StackChoices.Backend).Options.Where(o => o.Id != StackIds.None && o.Id != settled[StackChoices.Backend]))
        {
            Try($"{backend.Name} as the backend", settled[StackChoices.Frontend]!, backend.Id, StackChoices.BackendHost);
        }

        return options.Count == 0
            ? null
            : $"A different stack would avoid a new connection: {string.Join(", or ", options.Take(MaxAlternatives).Select(o => $"{o.Stack} could run on {o.Platform}"))}, which you've connected.";
    }

    // ---------------------------------------------------------------- the profile

    /// <summary>
    /// FR-645: the advice as a <c>stack_profile</c>: the settled stack as <c>inferred</c> layers (<c>none</c> where the brief needs
    /// none), the VCS fixed to the repository's host, and the recommendation beside them. When nothing fits, the layers are
    /// <c>unknown</c> with a question each, so it can't be approved until the Owner chooses the stack.
    /// </summary>
    public static ParsedStackProfile ToProfile(StackAdvice advice, StackCatalog catalog, StackVcsPick vcs, IReadOnlySet<string> connected)
    {
        ArgumentNullException.ThrowIfNull(advice);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(vcs);
        var fixedVcs = new StackProfileLayer { Option = vcs.Pack, Status = StackProfileLayerStatus.Fixed, Confidence = StackProfileConfidence.High };
        var narrative = advice.Summary.Replace("```", "`", StringComparison.Ordinal); // the profile block is the only fence
        if (!advice.Fits)
        {
            return new ParsedStackProfile(narrative, new StackProfileDocument
            {
                Layers = new StackProfileLayers(StackProfileLayer.Unknown, StackProfileLayer.Unknown, StackProfileLayer.Unknown, fixedVcs),
                Questions =
                [
                    .. new[] { StackLayers.Frontend, StackLayers.Backend, StackLayers.Data }
                        .Select(layer => new StackProfileQuestion(layer, $"Nothing in the catalog fits the brief. Which {layer} option should the project use, if any?")),
                ],
                Recommendation = new StackProfileRecommendation { Fits = false, Summary = advice.Summary, Uncovered = advice.Uncovered },
            });
        }

        var settled = Settle(advice, catalog, vcs, connected);
        StackProfileLayer Layer(string choice) => settled.Option(choice) is var option && option == StackIds.None
            ? new StackProfileLayer { Status = StackProfileLayerStatus.None }
            : new StackProfileLayer { Option = option, Mode = choice == StackChoices.Data ? catalog.Choice(choice).Find(option)?.Mode : null, Status = StackProfileLayerStatus.Inferred };
        string? Hosted(string choice) => settled.Option(choice) is var host && host == StackIds.None ? null : host;

        return new ParsedStackProfile(narrative, new StackProfileDocument
        {
            Layers = new StackProfileLayers(Layer(StackChoices.Frontend), Layer(StackChoices.Backend), Layer(StackChoices.Data), fixedVcs),
            Hosts = new StackProfileHosts
            {
                FrontendHost = Hosted(StackChoices.FrontendHost),
                BackendHost = Hosted(StackChoices.BackendHost),
                DatabaseHost = Hosted(StackChoices.DatabaseHost),
                OriginModel = settled.OriginModel,
            },
            Recommendation = new StackProfileRecommendation
            {
                Fits = true,
                Summary = advice.Summary,
                Choices = settled.Choices,
                Uncovered = advice.Uncovered,
                DifferentStack = settled.DifferentStack,
            },
        });
    }
}

using static Tevrin.Packs.Markets.MarketsJson;

namespace Tevrin.Packs.Markets.Tests;

// FR-621 (1.1.0): the risk limits are the risk-limits rule; the 0.9.0 readers of its inputs stay with its tests.

/// <summary>§4.99: <c>desk_profile</c>, with its defaults (5, 25, false, 3, none restricted).</summary>
public sealed record DeskProfile(decimal MaxPositionPct, decimal MaxSectorPct, bool AllowShort, int MinConviction, IReadOnlyList<string> Restricted)
{
    public static DeskProfile Default { get; } = new(5, 25, false, 3, []);

    public static DeskProfile Read(string json)
    {
        using var document = Parse(json, MarketsArtifacts.DeskProfile);
        var root = document.RootElement;
        return new(
            Num(root, "maxPositionPct") ?? Default.MaxPositionPct,
            Num(root, "maxSectorPct") ?? Default.MaxSectorPct,
            Bool(root, "allowShort"),
            Num(root, "minConviction") is { } min ? (int)min : Default.MinConviction,
            [.. Strings(root, "restricted").Select(s => s.Trim().ToUpperInvariant()).Where(s => s.Length > 0)]);
    }
}

/// <summary>§4.99: one paper position of <c>portfolio</c>.</summary>
public sealed record Position(string Symbol, string Sector, decimal ValuePct);

/// <summary>§4.99: <c>portfolio</c>: <c>{ positions: [{ symbol, sector, valuePct }] }</c>. Nothing here is a broker
/// position: it's what the desk owner says the paper book holds.</summary>
public sealed record Portfolio(IReadOnlyList<Position> Positions)
{
    public static Portfolio Empty { get; } = new([]);

    public static Portfolio Read(string json)
    {
        using var document = Parse(json, MarketsArtifacts.Portfolio);
        return new([.. Arr(document.RootElement, "positions").Select(p => new Position(
            (Str(p, "symbol") ?? string.Empty).Trim().ToUpperInvariant(), (Str(p, "sector") ?? string.Empty).Trim(), Num(p, "valuePct") ?? 0))]);
    }
}

/// <summary>§4.99: the proposal's action.</summary>
public enum ProposalAction
{
    Buy = 0,
    ShortSide = 1,
    Hold = 2,
    Avoid = 3,
}

/// <summary>§4.99: <c>proposal</c>.</summary>
public sealed record Proposal(
    ProposalAction Action,
    decimal SizePct,
    decimal? StopPct,
    int HorizonDays,
    decimal UpProbability,
    int Conviction,
    string Thesis,
    string Invalidation,
    string Rationale)
{
    /// <summary>The stored form of an action.</summary>
    public static string Wire(ProposalAction action) => action switch
    {
        ProposalAction.Buy => "buy",
        ProposalAction.ShortSide => "short",
        ProposalAction.Hold => "hold",
        _ => "avoid",
    };

    public static Proposal Read(string json)
    {
        using var document = Parse(json, MarketsArtifacts.Proposal);
        var root = document.RootElement;
        var action = Str(root, "action") switch
        {
            "buy" => ProposalAction.Buy,
            "short" => ProposalAction.ShortSide,
            "hold" => ProposalAction.Hold,
            "avoid" => ProposalAction.Avoid,
            var other => throw new FormatException($"proposal has action '{other}'; use buy, short, hold or avoid."),
        };
        return new(
            action,
            Num(root, "sizePct") ?? 0,
            Num(root, "stopPct"),
            (int)(Num(root, "horizonDays") ?? 0),
            Num(root, "upProbability") ?? 0,
            (int)(Num(root, "conviction") ?? 0),
            Str(root, "thesis") ?? string.Empty,
            Str(root, "invalidation") ?? string.Empty,
            Str(root, "rationale") ?? string.Empty);
    }
}

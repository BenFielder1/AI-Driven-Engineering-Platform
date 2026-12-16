using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Packs.Markets.MarketsJson;

namespace Tevrin.Packs.Markets;

/// <summary>
/// FR-424, §4.99: the pure risk limits on a <c>proposal</c>, in rule order. K1, K2, K3 and K5 apply to <c>buy</c> and
/// <c>short</c>; K4 to every action:
/// <list type="bullet">
/// <item>K1: <c>sizePct</c> plus what the portfolio already holds of the symbol is at most <c>maxPositionPct</c>;</item>
/// <item>K2: when the request names a sector, what the portfolio holds of it (case-insensitive) plus <c>sizePct</c> is at
/// most <c>maxSectorPct</c>;</item>
/// <item>K3: <c>stopPct</c> is given and 1–25;</item>
/// <item>K4: <c>hold</c> and <c>avoid</c> have <c>sizePct</c> 0, and a conviction below <c>minConviction</c> must be
/// <c>hold</c> or <c>avoid</c>;</item>
/// <item>K5: <c>short</c> needs <c>allowShort</c>.</item>
/// </list>
/// </summary>
public static class RiskLimitRules
{
    public const decimal MinStopPct = 1;

    public const decimal MaxStopPct = 25;

    public static IReadOnlyList<string> Check(Proposal proposal, DeskProfile profile, Portfolio portfolio, ResearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(request);
        var findings = new List<string>();
        var position = proposal.Action is ProposalAction.Buy or ProposalAction.ShortSide;
        if (position)
        {
            var held = portfolio.Positions.Where(p => string.Equals(p.Symbol, request.Symbol, StringComparison.OrdinalIgnoreCase)).Sum(p => p.ValuePct);
            var total = held + proposal.SizePct;
            if (total > profile.MaxPositionPct)
            {
                findings.Add(held == 0
                    ? $"K1: size {Show(proposal.SizePct)}% is over the {Show(profile.MaxPositionPct)}% limit"
                    : $"K1: size {Show(proposal.SizePct)}% plus the {Show(held)}% already held is {Show(total)}%, over the {Show(profile.MaxPositionPct)}% limit");
            }

            if (request.Sector is { } sector)
            {
                var sectorTotal = portfolio.Positions.Where(p => string.Equals(p.Sector, sector, StringComparison.OrdinalIgnoreCase)).Sum(p => p.ValuePct)
                    + proposal.SizePct;
                if (sectorTotal > profile.MaxSectorPct)
                {
                    findings.Add($"K2: {sector} would be {Show(sectorTotal)}%, over {Show(profile.MaxSectorPct)}%");
                }
            }

            if (proposal.StopPct is not { } stop)
            {
                findings.Add($"K3: a {Proposal.Wire(proposal.Action)} needs stopPct {Show(MinStopPct)}–{Show(MaxStopPct)}");
            }
            else if (stop is < MinStopPct or > MaxStopPct)
            {
                findings.Add($"K3: stopPct {Show(stop)} is outside {Show(MinStopPct)}–{Show(MaxStopPct)}");
            }
        }
        else if (proposal.SizePct != 0)
        {
            findings.Add($"K4: {Proposal.Wire(proposal.Action)} has size {Show(proposal.SizePct)}%; hold and avoid have size 0");
        }

        if (position && proposal.Conviction < profile.MinConviction)
        {
            findings.Add($"K4: conviction {Count(proposal.Conviction)} is below the desk's {Count(profile.MinConviction)}, so the action must be hold or avoid");
        }

        if (proposal.Action == ProposalAction.ShortSide && !profile.AllowShort)
        {
            findings.Add("K5: short needs allowShort on the desk profile");
        }

        return findings;
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>FR-424: <c>markets.risk-limits</c>, the <c>validate</c> guard on <c>propose</c>: the engine adapter of
/// <see cref="RiskLimitRules"/>, reading the run's pinned <c>desk_profile</c> and <c>portfolio</c> and its
/// <c>research_request</c>. Its findings go back to the portfolio manager, who revises the size.</summary>
public sealed class RiskLimitsGuard(IMarketsInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("markets.risk-limits: there is no proposal to check.");
        }

        var request = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.ResearchRequest, cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            return GuardResult.Fail("markets.risk-limits: the run has no research_request.");
        }

        var profile = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.DeskProfile, cancellationToken).ConfigureAwait(false);
        var portfolio = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.Portfolio, cancellationToken).ConfigureAwait(false);
        try
        {
            var findings = RiskLimitRules.Check(
                Proposal.Read(output.Content),
                profile is null ? DeskProfile.Default : DeskProfile.Read(profile),
                portfolio is null ? Portfolio.Empty : Portfolio.Read(portfolio),
                ResearchRequest.Read(request));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("markets.risk-limits: " + e.Message);
        }
    }
}

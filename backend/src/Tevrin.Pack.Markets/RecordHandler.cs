using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Pack.Markets.MarketsJson;

namespace Tevrin.Pack.Markets;

/// <summary>
/// FR-425, §5.4: the pure <c>decision_record</c>: the proposal's action, the symbol, the entry close and date (the
/// snapshot's last close and its date), the size, stop, horizon and <c>upProbability</c>, a summary (the rationale, at
/// most <see cref="MaxSummary"/> characters) and the run id. It's a paper record: nothing is traded.
/// </summary>
public static class RecordRules
{
    public const int MaxSummary = 2000;

    public static string DecisionRecordJson(Proposal proposal, PriceSnapshot snapshot, ResearchRequest request, Guid runId)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(request);
        var close = snapshot.LastClose ?? throw new FormatException("price_snapshot has no lastClose.");
        var date = snapshot.AsOf ?? throw new FormatException("price_snapshot has no asOf.");
        var summary = proposal.Rationale.Trim() is { Length: > 0 } rationale ? rationale : proposal.Thesis.Trim();
        return Write(w =>
        {
            w.WriteString("action", Proposal.Wire(proposal.Action));
            w.WriteString("symbol", request.Symbol.Length > 0 ? request.Symbol : snapshot.Symbol);
            w.WriteNumber("entryClose", close);
            w.WriteString("entryDate", Date(date));
            w.WriteNumber("sizePct", proposal.SizePct);
            if (proposal.StopPct is { } stop)
            {
                w.WriteNumber("stopPct", stop);
            }

            w.WriteNumber("horizonDays", proposal.HorizonDays);
            w.WriteNumber("upProbability", proposal.UpProbability);
            w.WriteString("summary", summary.Length > MaxSummary ? summary[..(MaxSummary - 1)] + "…" : summary);
            w.WriteString("runId", runId.ToString("D"));
        });
    }
}

/// <summary>
/// FR-425: <c>markets.record</c>. It reads the run's (approved, in strict mode) <c>proposal</c>, <c>price_snapshot</c> and
/// <c>research_request</c>, and completes with the <c>decision_record</c>. It reads no market data and calls nothing
/// outside Tevrin: the decision is a paper record only.
/// </summary>
public sealed class RecordHandler(IMarketsInputsSource inputs) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var proposal = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.Proposal, cancellationToken).ConfigureAwait(false);
        var snapshot = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.PriceSnapshot, cancellationToken).ConfigureAwait(false);
        var request = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.ResearchRequest, cancellationToken).ConfigureAwait(false);
        if (proposal is null || snapshot is null || request is null)
        {
            return MarketsResults.Failed("markets.record: the run has no proposal, price_snapshot or research_request.");
        }

        try
        {
            return MarketsResults.Completed(RecordRules.DecisionRecordJson(
                Proposal.Read(proposal), PriceSnapshot.Read(snapshot), ResearchRequest.Read(request), context.RunId));
        }
        catch (FormatException e)
        {
            return MarketsResults.Failed("markets.record: " + e.Message);
        }
    }
}

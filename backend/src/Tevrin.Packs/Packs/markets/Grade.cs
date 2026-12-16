using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using static Tevrin.Packs.Markets.MarketsJson;

namespace Tevrin.Packs.Markets;

/// <summary>FR-427: one stored grade check output: its follow-up label, when it was stored, and its content.</summary>
public sealed record GradeCheckOutput(string? Label, DateTimeOffset CreatedAt, string Content);

/// <summary>§4.100: what one grade check decided: the outcome, the outcomes to record and the <c>grade</c> output.</summary>
public sealed record GradeDecision(StageHandlerOutcome Outcome, int BarsAfterEntry, IReadOnlyList<OutcomeObservation> Outcomes, string Output);

/// <summary>
/// FR-426, §4.100: the pure grading rules. The bar count is the number of finished daily bars dated after the entry date
/// (trading days, D-0.9.0-20). For k = 1, 5 and 20 reached and not yet current on the run (<see cref="OutcomesFact"/>),
/// it records <c>return_&lt;k&gt;</c> = round_half_up((close_k ÷ basis − 1) × 100, 2). The basis is the entry date's own bar
/// close when the source returns it (D-0.9.0-30: the bars are split-adjusted as of the check, so a split after the entry
/// rescales the entry bar too, and the return stays right), else the recorded <c>entryClose</c>. At 20 bars it also records
/// <c>direction_20d</c> (1 when <c>return_20d</c> &gt; 0, else 0) and completes; before that it waits. The output is
/// <c>{ barsAfterEntry, returns }</c>, every return reached.
/// </summary>
public static class GradeRules
{
    /// <summary>
    /// FR-427: the newest grade check's output, for the post-mortem's <c>{{GRADES}}</c>. Each check stores its output under
    /// its own label (<c>followup:1d#n</c>), so every one is version 1: the newest is the highest check number
    /// (<see cref="FollowUpRules.ReadCheckLabel"/>), then the latest stored. <c>null</c> when there is none.
    /// </summary>
    public static string? NewestCheck(IEnumerable<GradeCheckOutput> outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        return outputs
            .OrderByDescending(o => FollowUpRules.ReadCheckLabel(o.Label)?.Check ?? 0)
            .ThenByDescending(o => o.CreatedAt)
            .FirstOrDefault()?.Content;
    }

    /// <summary>§4.100: the trading-day horizons graded, and their metrics.</summary>
    public static IReadOnlyList<(int Bars, string Metric)> Horizons { get; } =
        [(1, MarketsMetrics.Return1d), (5, MarketsMetrics.Return5d), (20, MarketsMetrics.Return20d)];

    public const int FinalBars = 20;

    public static GradeDecision Decide(DecisionRecord record, IEnumerable<DailyBar> bars, OutcomesFact? current, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(bars);
        var after = bars.Where(b => b.Date > record.EntryDate && PriceSnapshotRules.IsComplete(b.Date, now))
            .GroupBy(b => b.Date).Select(g => g.First()).OrderBy(b => b.Date).ToList();
        var basis = bars.FirstOrDefault(b => b.Date == record.EntryDate)?.Close is { } adjusted and > 0 ? adjusted : record.EntryClose;
        var returns = new List<(string Metric, decimal Value, DailyBar Bar)>();
        foreach (var (k, metric) in Horizons.Where(h => after.Count >= h.Bars))
        {
            var bar = after[k - 1];
            returns.Add((metric, PriceSnapshotRules.Round((bar.Close / basis - 1) * 100, 2)!.Value, bar));
        }

        var outcomes = returns.Where(r => current?.Has(r.Metric) != true)
            .Select(r => new OutcomeObservation(r.Metric, (double)r.Value)
            {
                Note = $"{record.Symbol} closed {Show(r.Bar.Close)} on {Date(r.Bar.Date)}, against the entry close {Show(basis)} on {Date(record.EntryDate)}.",
            })
            .ToList();
        var done = after.Count >= FinalBars;
        if (done && current?.Has(MarketsMetrics.Direction20d) != true)
        {
            var up = returns.Single(r => r.Metric == MarketsMetrics.Return20d).Value > 0;
            outcomes.Add(new OutcomeObservation(MarketsMetrics.Direction20d, up ? 1 : 0)
            {
                Note = up ? $"{record.Symbol} was up after {FinalBars} trading days." : $"{record.Symbol} wasn't up after {FinalBars} trading days.",
            });
        }

        var output = Write(w =>
        {
            w.WriteNumber("barsAfterEntry", after.Count);
            w.WriteStartObject("returns");
            foreach (var (metric, value, _) in returns)
            {
                w.WriteNumber(metric, value);
            }

            w.WriteEndObject();
        });
        return new(done ? StageHandlerOutcome.Completed : StageHandlerOutcome.Waiting, after.Count, outcomes, output);
    }
}

/// <summary>
/// FR-426: <c>markets.grade</c>, the repeating follow-up (<c>every: 1d, for: 45d</c>). Each check reads the bars after the
/// entry date once (SPEC §8 rate). A price data failure fails that check only, with its code; the next day's stays due
/// (§4.88). A run with no <c>decision_record</c> (vetoed, so nothing was decided) completes its first check at once, with
/// no request, no outcome and no output.
/// </summary>
public sealed class GradeHandler(IMarketsInputsSource inputs, IPriceHistorySource source, TimeProvider time) : IStageHandler
{
    /// <summary>The message of a check on a run that decided nothing (a vetoed run).</summary>
    public const string NoDecision = "The run recorded no decision (it was vetoed), so there is nothing to grade.";

    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            // D-0.9.0-30: the engine schedules no follow-ups for a vetoed run; this stays as a defence.
            if (await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.DecisionRecord, cancellationToken).ConfigureAwait(false) is not { } json)
            {
                return new StageHandlerResult(StageHandlerOutcome.Completed, NoDecision);
            }

            var record = DecisionRecord.Read(json);
            var now = time.GetUtcNow();
            // From the entry date itself: its (split-adjusted) bar is the return basis.
            var from = new DateTimeOffset(record.EntryDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            var bars = await source.GetDailyBarsAsync(record.Symbol, from, now, cancellationToken).ConfigureAwait(false);
            var decision = GradeRules.Decide(record, bars, context.Facts.Get<OutcomesFact>(), now);
            var counted = decision.BarsAfterEntry.ToString(CultureInfo.InvariantCulture);
            return new StageHandlerResult(
                decision.Outcome,
                decision.Outcome == StageHandlerOutcome.Completed
                    ? $"Graded after {counted} trading days."
                    : $"{counted} of {GradeRules.FinalBars} trading days so far.")
            {
                Output = decision.Output,
                Outcomes = decision.Outcomes,
            };
        }
        catch (PriceHistoryException e)
        {
            return MarketsResults.Failed(e);
        }
        catch (FormatException e)
        {
            return MarketsResults.Failed("markets.grade: " + e.Message);
        }
    }
}

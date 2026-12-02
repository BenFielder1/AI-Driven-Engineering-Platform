using System.Globalization;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-354 (0.8.0): one <c>followups:</c> entry: stage <see cref="Stage"/> runs once per duration in <see cref="After"/>
/// (kept as written, e.g. <c>1d</c>), measured from the run's <c>completed_at</c> (§4.70). FR-394 (0.9.0): or, instead
/// of <c>after</c>, it repeats: a check every <see cref="Every"/> for up to <see cref="For"/> (§4.88).
/// </summary>
public sealed record FollowUpDefinition(string Stage, IReadOnlyList<string> After)
{
    /// <summary>FR-394: the repeat interval as written (e.g. <c>1d</c>), or <c>null</c> for a one-off entry.</summary>
    public string? Every { get; init; }

    /// <summary>FR-394: how long a repeating entry keeps checking, as written (e.g. <c>400d</c>), or <c>null</c>.</summary>
    public string? For { get; init; }

    /// <summary>FR-394: whether the entry repeats (<c>every</c> is set).</summary>
    public bool Repeats => Every is not null;
}

/// <summary>FR-354, §4.70: follow-up durations, due times and output labels (pure).</summary>
public static partial class FollowUpRules
{
    /// <summary>The placeholder a follow-up's prompt reads the run's outcome scores from (FR-353): <c>{{OUTCOME_SCORES}}</c>.</summary>
    public const string OutcomeScoresPlaceholder = "OUTCOME_SCORES";

    /// <summary>The outcome scores as one <c>metric: score</c> line each (invariant culture), or <c>(none)</c>.</summary>
    public static string RenderScores(IEnumerable<(string Metric, double Score)> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        return RenderScores(scores.Select(s => (s.Metric, (string?)null, s.Score)));
    }

    /// <summary>FR-396 (0.9.0): as above, a fan-out branch's score as <c>metric (branch): score</c>, the same way
    /// <c>with_outcomes</c> renders it; a score without a branch is unchanged.</summary>
    public static string RenderScores(IEnumerable<(string Metric, string? Branch, double Score)> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        var lines = scores.Select(s =>
            $"{s.Metric}{(s.Branch is { } branch ? $" ({branch})" : string.Empty)}: {s.Score.ToString("0.####", CultureInfo.InvariantCulture)}").ToList();
        return lines.Count == 0 ? "(none)" : string.Join('\n', lines);
    }

    /// <summary>
    /// FR-354: a follow-up job does nothing when its run isn't <c>completed</c> (cancelled before it was due, or not done) or
    /// its execution belongs to another run or has already finished (a redelivery).
    /// </summary>
    public static bool IsStale(Entities.PipelineRun run, Entities.StageExecution? execution)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Status != GenericRunStatus.Completed
            || (execution is not null && (execution.PipelineRunId != run.Id || execution.ExitedAt is not null || execution.FollowUp is null));
    }

    /// <summary>The prefix of a follow-up's label: <c>followup:&lt;duration&gt;</c>.</summary>
    public const string LabelPrefix = "followup:";

    /// <summary>
    /// A duration <c>&lt;n&gt;d</c>, <c>&lt;n&gt;h</c> or <c>&lt;n&gt;m</c> (days of 24 h, hours, minutes; no timezone applies),
    /// with <c>n</c> a positive integer; <c>null</c> when it isn't one or isn't greater than zero.
    /// </summary>
    public static TimeSpan? ParseDuration(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 2)
        {
            return null;
        }

        var digits = text[..^1];
        if (!digits.All(char.IsAsciiDigit)
            || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || n <= 0
            || n > 36_500L * 24 * 60)
        {
            return null;
        }

        return text[^1] switch
        {
            'd' when n <= 36_500 => TimeSpan.FromDays(n),
            'h' when n <= 36_500L * 24 => TimeSpan.FromHours(n),
            'm' => TimeSpan.FromMinutes(n),
            _ => null,
        };
    }

    /// <summary>§4.70: a follow-up's due time, <c>completed_at + after</c>.</summary>
    public static DateTimeOffset DueAt(DateTimeOffset completedAt, TimeSpan after) => completedAt + after;

    /// <summary>The label a follow-up's outputs and execution carry: <c>followup:&lt;duration&gt;</c>.</summary>
    public static string Label(string duration) => LabelPrefix + duration;

    /// <summary>Whether <paramref name="label"/> is a follow-up label.</summary>
    public static bool IsLabel(string? label) => label is not null && label.StartsWith(LabelPrefix, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="stageId"/> is a follow-up stage of <paramref name="definition"/>.</summary>
    public static bool IsFollowUpStage(PipelineDefinition definition, string? stageId)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.FollowUps.Any(f => string.Equals(f.Stage, stageId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether <paramref name="label"/> is a declared follow-up of <paramref name="stageId"/> (the stage is a follow-up
    /// stage and the duration is in its <c>after</c>, or, FR-394, the label is check <c>n</c> of its repeat with
    /// 1 ≤ n ≤ the last check).
    /// </summary>
    public static bool IsDeclared(PipelineDefinition definition, string? stageId, string? label)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!IsLabel(label))
        {
            return false;
        }

        var check = ReadCheckLabel(label);
        return definition.FollowUps.Any(f => string.Equals(f.Stage, stageId, StringComparison.Ordinal)
            && (check is { } c
                ? string.Equals(f.Every, c.Every, StringComparison.Ordinal) && Repeat(f) is { } repeat && c.Check <= repeat.LastCheck
                : f.After.Contains(label![LabelPrefix.Length..], StringComparer.Ordinal)));
    }

    /// <summary>FR-394: the follow-up entry of <paramref name="stageId"/>, or <c>null</c>.</summary>
    public static FollowUpDefinition? EntryOf(PipelineDefinition definition, string? stageId)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.FollowUps.FirstOrDefault(f => string.Equals(f.Stage, stageId, StringComparison.Ordinal));
    }

    /// <summary>
    /// FR-354 (D-0.9.0-30): the follow-ups a run that completed with <paramref name="outcome"/> schedules. A run that ended
    /// <c>vetoed</c> (FR-344 <c>on_veto: { end: vetoed }</c>) decided nothing, so it schedules none: no check or agent
    /// follow-up runs on it. Any other completion schedules <see cref="Schedule(PipelineDefinition, DateTimeOffset)"/>.
    /// </summary>
    public static IReadOnlyList<ScheduledFollowUp> Schedule(PipelineDefinition definition, DateTimeOffset completedAt, string? outcome) =>
        string.Equals(outcome, RunDriverRules.VetoedOutcome, StringComparison.Ordinal) ? [] : Schedule(definition, completedAt);

    /// <summary>
    /// §4.70: every follow-up a run completed at <paramref name="completedAt"/> schedules: the stage, its label and its due
    /// time, in declared order (durations that don't parse are skipped; the validator rejects them).
    /// </summary>
    public static IReadOnlyList<ScheduledFollowUp> Schedule(PipelineDefinition definition, DateTimeOffset completedAt)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var scheduled = new List<ScheduledFollowUp>();
        foreach (var f in definition.FollowUps)
        {
            if (f.Repeats)
            {
                // FR-394: a repeating entry queues its first check; each check queues the next (§4.88).
                if (Repeat(f) is { } repeat)
                {
                    scheduled.Add(new ScheduledFollowUp(f.Stage, CheckLabel(f.Every!, 1), CheckDueAt(completedAt, repeat.Every, 1)));
                }

                continue;
            }

            scheduled.AddRange(
                from after in f.After
                let span = ParseDuration(after)
                where span is not null
                select new ScheduledFollowUp(f.Stage, Label(after), DueAt(completedAt, span.Value)));
        }

        return scheduled;
    }
}

/// <summary>FR-354: one follow-up to queue: stage <see cref="Stage"/> with label <see cref="Label"/> at <see cref="DueAt"/>.</summary>
public sealed record ScheduledFollowUp(string Stage, string Label, DateTimeOffset DueAt);

using System.Globalization;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-357: one earlier run that may give a <c>from_runs</c> input an item: the run, how and when it ended, and the final
/// version of the input's artifact in it: its newest version that is no map item and not superseded, a plain version
/// (no variant) first, else the newest follow-up output (<c>followup:&lt;duration&gt;</c>, FR-354). The version's status
/// and stored hash let the reader drop content that fails its integrity check (FR-20).
/// </summary>
public sealed record RunsInputCandidate(
    Guid RunId, string PipelineId, GenericRunStatus Status, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, string Content)
{
    /// <summary>FR-619: the run's outcome (<c>vetoed</c>, or <c>null</c>), which tells a vetoed run from a completed one.</summary>
    public string? Outcome { get; init; }

    public Artifacts.ArtifactStatus ArtifactStatus { get; init; } = Artifacts.ArtifactStatus.Locked;

    public string ContentHash { get; init; } = string.Empty;

    /// <summary>FR-376: the run's current (not superseded) declared outcome scores, read only for an input with
    /// <c>with_outcomes: true</c>.</summary>
    public IReadOnlyList<RunOutcome> Outcomes { get; init; } = [];
}

/// <summary>FR-376 (0.9.0): one current declared outcome of a run in a <c>from_runs</c> list item: the metric, the
/// recorded value, the prediction it was scored against (<c>probability_brier</c> only), the score and when it was
/// observed.</summary>
public sealed record RunOutcome(string Metric, double Value, double? Prediction, double Score, DateTimeOffset ObservedAt)
{
    /// <summary>FR-396 (0.9.0): the fan-out branch the score is about (agent key or <c>sample-&lt;n&gt;</c>); <c>null</c> otherwise.</summary>
    public string? Branch { get; init; }
}

/// <summary>FR-619 (1.1.0, §4.130): the run a <c>from_runs</c> list item came from: its id, start, completion and how it
/// stands (<see cref="RunsInputRules.StatusOf"/>), written into a declared input's item as <c>runId</c>,
/// <c>startedAt</c>, <c>completedAt</c> and <c>status</c>.</summary>
public sealed record RunsItemRun(Guid RunId, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, string Status);

/// <summary>FR-357: the list one <c>from_runs</c> input collected (FR-346 shape), with the placeholder an agent reads it as.</summary>
public sealed record RunsInputList(RunsInputDefinition Input, string Placeholder, IReadOnlyList<AggregateItem> Items);

/// <summary>FR-357: what a handler stage with <c>from_runs</c> inputs receives as a fact: one list per input, in
/// <c>inputs:</c> order.</summary>
public sealed record RunsInputFact(IReadOnlyList<RunsInputList> Lists)
{
    /// <summary>The list of the input reading <paramref name="artifact"/> from <paramref name="pipeline"/>, or <c>null</c>.</summary>
    public RunsInputList? For(string pipeline, string artifact) =>
        Lists.FirstOrDefault(l => string.Equals(l.Input.Pipeline, pipeline, StringComparison.Ordinal)
            && string.Equals(l.Input.Artifact, artifact, StringComparison.Ordinal));
}

/// <summary>
/// FR-357 (§3.6, D-0.8.0-23): the pure rules of a <c>from_runs</c> stage input. The list holds the final version of the
/// artifact from each of the project's runs of the named pipeline that ended with the input's status within the window
/// (measured back from now, inclusive), the current run left out, newest completion first, at most
/// <see cref="RunsInputDefinition.MaxRuns"/> runs. Each item is labelled with its run's start time (UTC, to the second).
/// An agent reads the list as <c>{{&lt;ARTIFACT&gt;_RUNS}}</c>.
/// </summary>
public static class RunsInputRules
{
    /// <summary>The placeholder suffix of a <c>from_runs</c> list: <c>{{&lt;ARTIFACT&gt;_RUNS}}</c>.</summary>
    public const string RunsSuffix = "_RUNS";

    /// <summary>The item label format: the run's start time, e.g. <c>2030-12-02T06:00:00Z</c>.</summary>
    public const string LabelFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>The placeholder an agent reads <paramref name="input"/>'s list as (e.g. <c>SCORES_RUNS</c>).</summary>
    public static string Placeholder(RunsInputDefinition input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Agents.AgentPromptPlaceholders.Of(input.Artifact) + RunsSuffix;
    }

    /// <summary>FR-619: a run listed by <c>statuses</c> that completed after a veto.</summary>
    public const string VetoedStatus = OnVetoDefinition.Vetoed;

    /// <summary>FR-619: in <c>statuses</c>, every run that hasn't ended (active, running, waiting on a gate or an input).</summary>
    public const string ActiveStatus = "active";

    /// <summary>FR-619 (1.1.0, §4.130): what <c>statuses</c> may list: <c>completed</c> (completed, not vetoed),
    /// <c>vetoed</c> (completed after a veto), <c>failed</c>, <c>cancelled</c> and <c>active</c> (not ended).</summary>
    public static IReadOnlyList<string> Statuses { get; } = ["completed", VetoedStatus, "failed", "cancelled", ActiveStatus];

    /// <summary>FR-619: the generic statuses a <c>statuses</c> list names besides <c>completed</c> and <c>vetoed</c>, and
    /// whether it lists completed and vetoed runs.</summary>
    public static (IReadOnlyList<GenericRunStatus> Others, bool Completed, bool Vetoed) StatusFilter(IReadOnlyList<string> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        var others = new List<GenericRunStatus>();
        if (statuses.Contains("failed"))
        {
            others.Add(GenericRunStatus.Failed);
        }

        if (statuses.Contains("cancelled"))
        {
            others.Add(GenericRunStatus.Cancelled);
        }

        if (statuses.Contains(ActiveStatus))
        {
            others.AddRange([GenericRunStatus.Active, GenericRunStatus.Running, GenericRunStatus.WaitingOnGate, GenericRunStatus.WaitingOnInput]);
        }

        return (others, statuses.Contains("completed"), statuses.Contains(VetoedStatus));
    }

    /// <summary>FR-619: how a run stands, as <c>statuses</c> and a list item's <c>status</c> name it.</summary>
    public static string StatusOf(GenericRunStatus status, string? outcome) => status switch
    {
        GenericRunStatus.Completed when string.Equals(outcome, VetoedStatus, StringComparison.Ordinal) => VetoedStatus,
        GenericRunStatus.Completed => "completed",
        GenericRunStatus.Failed => "failed",
        GenericRunStatus.Cancelled => "cancelled",
        _ => ActiveStatus,
    };

    /// <summary>Whether a run of <paramref name="status"/> and <paramref name="outcome"/> is one <paramref name="input"/>
    /// lists: its <c>statuses</c>, or else its one <c>status</c> (a vetoed run is <c>completed</c> there, as before).</summary>
    public static bool Matches(RunsInputDefinition input, GenericRunStatus status, string? outcome)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Statuses is { } statuses ? statuses.Contains(StatusOf(status, outcome), StringComparer.Ordinal) : status == input.Status;
    }

    /// <summary>The time a run is placed in the window by: its completion; with <c>statuses</c>, its start until it ends.</summary>
    public static DateTimeOffset? WindowTime(RunsInputDefinition input, DateTimeOffset startedAt, DateTimeOffset? completedAt)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Statuses is null ? completedAt : completedAt ?? startedAt;
    }

    /// <summary>The earliest completion time in the window, or <c>null</c> when the window isn't a valid duration. FR-619:
    /// with <c>anchor: run_start</c> it is measured back from <paramref name="runStartedAt"/> (the current run's start).</summary>
    public static DateTimeOffset? Since(RunsInputDefinition input, DateTimeOffset now, DateTimeOffset? runStartedAt = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var anchor = input.Anchor == RunsWindowAnchor.RunStart && runStartedAt is { } start ? start : now;
        return FollowUpRules.ParseDuration(input.Window) is { } window ? anchor - window : null;
    }

    /// <summary>FR-619: the latest time in the window: now, or with <c>anchor: run_start</c> the current run's start, so
    /// the list stays the same however long the run goes on.</summary>
    public static DateTimeOffset Until(RunsInputDefinition input, DateTimeOffset now, DateTimeOffset? runStartedAt = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Anchor == RunsWindowAnchor.RunStart && runStartedAt is { } start && start < now ? start : now;
    }

    /// <summary>An item's label: its run's start time in UTC.</summary>
    public static string Label(DateTimeOffset startedAt) => startedAt.UtcDateTime.ToString(LabelFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// The list <paramref name="input"/> collects from <paramref name="candidates"/> for run <paramref name="currentRunId"/>
    /// at <paramref name="now"/>: the input's pipeline and status, completed within the window, not the current run,
    /// newest completion first (then newest start), capped at <see cref="RunsInputDefinition.MaxRuns"/>.
    /// </summary>
    public static IReadOnlyList<AggregateItem> Select(
        RunsInputDefinition input, IEnumerable<RunsInputCandidate> candidates, Guid currentRunId, DateTimeOffset now, DateTimeOffset? runStartedAt = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(candidates);
        if (Since(input, now, runStartedAt) is not { } since)
        {
            return [];
        }

        var until = Until(input, now, runStartedAt);
        return [.. candidates
            .Where(c => c.RunId != currentRunId
                && string.Equals(c.PipelineId, input.Pipeline, StringComparison.Ordinal)
                && Matches(input, c.Status, c.Outcome)
                && WindowTime(input, c.StartedAt, c.CompletedAt) is { } at && at >= since && at <= until)
            .OrderByDescending(c => WindowTime(input, c.StartedAt, c.CompletedAt))
            .ThenByDescending(c => c.StartedAt)
            .Take(RunsInputDefinition.MaxRuns)
            .Select(c => new AggregateItem(Label(c.StartedAt), c.Content)
            {
                Outcomes = input.WithOutcomes ? [.. c.Outcomes.OrderBy(o => o.Metric, StringComparer.Ordinal).ThenBy(o => o.Branch, StringComparer.Ordinal)] : null,
                // FR-619: an input with statuses also gives each item its run (id, start, completion, status); the
                // legacy form keeps its items as before.
                Run = input.Statuses is null ? null : new RunsItemRun(c.RunId, c.StartedAt, c.CompletedAt, StatusOf(c.Status, c.Outcome)),
            })];
    }

    /// <summary>
    /// FR-357, FR-376: a <c>from_runs</c> list rendered for an agent prompt, as <see cref="FanOutRules.RenderList"/> (each
    /// item under a <c>### &lt;label&gt;</c> heading); an item with outcomes (<c>with_outcomes: true</c>) is followed by an
    /// <c>Outcomes:</c> block, one <c>- metric: value v, prediction p, score s, observed t</c> line each, or
    /// <c>Outcomes: none recorded</c>. A list without outcomes renders exactly as before.
    /// </summary>
    public static string RenderList(IEnumerable<AggregateItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return string.Join("\n\n", items.Select(i => $"### {i.Label}\n{i.Content.Trim()}{RenderOutcomes(i.Outcomes)}"));
    }

    private static string RenderOutcomes(IReadOnlyList<RunOutcome>? outcomes)
    {
        if (outcomes is null)
        {
            return string.Empty;
        }

        if (outcomes.Count == 0)
        {
            return "\nOutcomes: none recorded";
        }

        static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        var lines = outcomes.Select(o =>
            $"- {o.Metric}{(o.Branch is { } b ? $" ({b})" : string.Empty)}: value {Number(o.Value)}{(o.Prediction is { } p ? $", prediction {Number(p)}" : string.Empty)}, score {Number(o.Score)}, observed {Label(o.ObservedAt)}");
        return "\nOutcomes:\n" + string.Join("\n", lines);
    }

    /// <summary>The input position of a stage's plain input <paramref name="plainIndex"/> in its YAML <c>inputs:</c> list,
    /// counting the <c>from_runs</c> entries before it (for error paths).</summary>
    public static int InputPosition(StageDefinition stage, int plainIndex)
    {
        ArgumentNullException.ThrowIfNull(stage);
        var position = plainIndex;
        foreach (var runs in stage.FromRuns.OrderBy(r => r.Position))
        {
            if (runs.Position <= position)
            {
                position++;
            }
        }

        return position;
    }
}

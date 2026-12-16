using System.Globalization;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>§4.84: the statuses of a tracked application, in the order <c>counts</c> lists them.</summary>
public static class ApplicationStatuses
{
    public const string Applied = "applied";

    public const string NoResponse = "no_response";

    public const string Interviewing = "interviewing";

    public const string Rejected = "rejected";

    public const string Offer = "offer";

    public const string NotSent = "not_sent";

    public static IReadOnlyList<string> All { get; } = [Applied, NoResponse, Interviewing, Rejected, Offer, NotSent];
}

/// <summary>§4.84: one <c>from_runs</c> item: its <c>application_record</c>, its run's start (the item label) and its
/// current declared outcomes (FR-376).</summary>
public sealed record DigestRecord(
    string RecordStatus, string Company, string Title, int FitScore, DateTimeOffset? SentAt, string? SentAtText, DateTimeOffset? RunStartedAt, IReadOnlyList<RunOutcome> Outcomes)
{
    /// <summary>Reads a list item (<see cref="AggregateItem.Content"/> is the record JSON). Malformed content throws
    /// <see cref="FormatException"/>.</summary>
    public static DigestRecord Read(AggregateItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        using var document = CareersJson.Parse(item.Content, CareersArtifacts.ApplicationRecord);
        var root = document.RootElement;
        var sentAt = CareersJson.Str(root, "sentAt");
        return new DigestRecord(
            CareersJson.Str(root, "status") ?? string.Empty,
            CareersJson.Str(root, "company") ?? string.Empty,
            CareersJson.Str(root, "title") ?? string.Empty,
            (int)(CareersJson.Num(root, "fitScore") ?? 0),
            Instant(sentAt),
            sentAt,
            Instant(item.Label),
            item.Outcomes ?? []);
    }

    /// <summary>The current value of declared outcome <paramref name="metric"/>, or <c>null</c> when not recorded.</summary>
    public double? Outcome(string metric) => Outcomes.FirstOrDefault(o => string.Equals(o.Metric, metric, StringComparison.Ordinal))?.Value;

    private static DateTimeOffset? Instant(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
}

/// <summary>
/// FR-390, §4.84: the digest stats, pure.
/// <list type="bullet">
/// <item><see cref="Status"/>, the first rule that matches: <c>not_sent</c> (the record's status); <c>offer</c> when
/// offer = 1; <c>interviewing</c> when interview = 1; <c>rejected</c> when interview = 0; <c>no_response</c> when
/// <c>sentAt</c> is ≥ <see cref="NoResponseDays"/> days before the stage time; else <c>applied</c>.</item>
/// <item><c>sent</c> counts every status but <c>not_sent</c>; <c>responseRate = (interviewing + offer + rejected) / sent</c>
/// to 2 decimal places (0 when nothing was sent); <c>meanFit</c> of sent records and <c>meanFitInterviewed</c> (interview =
/// 1) to 2 decimal places, or null when there are none; <c>brier.interview</c> the mean current interview score to 4
/// decimal places, or null.</item>
/// <item><c>applications</c> newest first: by <c>sentAt</c>, an unsent record by its run's start; ties keep the list's
/// order (newest completion first).</item>
/// </list>
/// </summary>
public static class DigestStatsRules
{
    /// <summary>D-0.9.0-11: days after sending with no outcome until an application is <c>no_response</c>.</summary>
    public const int NoResponseDays = 21;

    public const string InterviewMetric = "interview";

    public const string OfferMetric = "offer";

    public static string Status(DigestRecord record, DateTimeOffset stageTime)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.Equals(record.RecordStatus, ApplicationStatuses.NotSent, StringComparison.Ordinal))
        {
            return ApplicationStatuses.NotSent;
        }

        if (record.Outcome(OfferMetric) == 1)
        {
            return ApplicationStatuses.Offer;
        }

        return record.Outcome(InterviewMetric) switch
        {
            1 => ApplicationStatuses.Interviewing,
            0 => ApplicationStatuses.Rejected,
            _ => record.SentAt is { } sent && stageTime - sent >= TimeSpan.FromDays(NoResponseDays)
                ? ApplicationStatuses.NoResponse
                : ApplicationStatuses.Applied,
        };
    }

    /// <summary>The <c>digest_stats</c> JSON of <paramref name="records"/> at <paramref name="stageTime"/>.</summary>
    public static string Compute(IReadOnlyList<DigestRecord> records, int windowDays, DateTimeOffset stageTime)
    {
        ArgumentNullException.ThrowIfNull(records);
        var rows = records.Select((r, i) => (Record: r, Index: i, Status: Status(r, stageTime))).ToList();
        var counts = new JsonObject();
        foreach (var status in ApplicationStatuses.All)
        {
            counts[status] = rows.Count(r => r.Status == status);
        }

        var sent = rows.Where(r => r.Status != ApplicationStatuses.NotSent).ToList();
        var responded = sent.Count(r => r.Status is ApplicationStatuses.Interviewing or ApplicationStatuses.Offer or ApplicationStatuses.Rejected);
        var interviewed = rows.Where(r => r.Record.Outcome(InterviewMetric) == 1).ToList();
        var interviewScores = rows
            .SelectMany(r => r.Record.Outcomes.Where(o => string.Equals(o.Metric, InterviewMetric, StringComparison.Ordinal)))
            .Select(o => o.Score)
            .ToList();

        var applications = rows
            .OrderByDescending(r => r.Record.SentAt ?? r.Record.RunStartedAt ?? DateTimeOffset.MinValue)
            .ThenBy(r => r.Index)
            .Select(r => (JsonNode)new JsonObject
            {
                ["company"] = r.Record.Company,
                ["title"] = r.Record.Title,
                ["status"] = r.Status,
                ["fitScore"] = r.Record.FitScore,
                ["sentAt"] = r.Status == ApplicationStatuses.NotSent ? null : r.Record.SentAtText,
            });

        return CareersJson.Write(new JsonObject
        {
            ["windowDays"] = windowDays,
            ["counts"] = counts,
            ["sent"] = sent.Count,
            ["responseRate"] = sent.Count == 0 ? 0 : Round((double)responded / sent.Count, 2),
            ["meanFit"] = sent.Count == 0 ? null : Round(sent.Average(r => r.Record.FitScore), 2),
            ["meanFitInterviewed"] = interviewed.Count == 0 ? null : Round(interviewed.Average(r => r.Record.FitScore), 2),
            ["brier"] = new JsonObject { [InterviewMetric] = interviewScores.Count == 0 ? null : Round(interviewScores.Average(), 4) },
            ["applications"] = new JsonArray([.. applications]),
        });
    }

    /// <summary>The window of a <c>from_runs</c> input in whole days (<c>30d</c> → 30), or 0 when it isn't a duration.</summary>
    public static int WindowDays(RunsInputDefinition input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return FollowUpRules.ParseDuration(input.Window) is { } window ? (int)Math.Round(window.TotalDays, MidpointRounding.AwayFromZero) : 0;
    }

    private static JsonValue Round(double value, int digits) => JsonValue.Create(Math.Round(value, digits, MidpointRounding.AwayFromZero));
}

/// <summary>FR-390: <c>careers.digest-stats</c>, the engine adapter of <see cref="DigestStatsRules"/>. It reads the
/// <c>from_runs</c> list of <c>job-application</c> <c>application_record</c>s (a <see cref="RunsInputFact"/>, with outcomes)
/// and completes with the <c>digest_stats</c> JSON as its output; the stage time is <paramref name="time"/>'s now.</summary>
public sealed class DigestStatsHandler(TimeProvider time) : IStageHandler
{
    /// <summary>The pipeline the digest reads (<c>job-application</c>).</summary>
    public const string SourcePipeline = CareersPack.ApplicationPipelineId;

    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<RunsInputFact>()?.For(SourcePipeline, CareersArtifacts.ApplicationRecord) is not { } list)
        {
            return Task.FromResult(CareersHandlerResults.Failed("careers.digest-stats: the stage has no application_record list."));
        }

        try
        {
            var records = list.Items.Select(DigestRecord.Read).ToList();
            return Task.FromResult(CareersHandlerResults.Completed(
                DigestStatsRules.Compute(records, DigestStatsRules.WindowDays(list.Input), time.GetUtcNow())));
        }
        catch (FormatException e)
        {
            return Task.FromResult(CareersHandlerResults.Failed("careers.digest-stats: " + e.Message));
        }
    }
}

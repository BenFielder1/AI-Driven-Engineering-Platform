using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Careers;

/// <summary>§5.1: the person's <c>submission</c> (Mark sent).</summary>
public sealed record Submission(bool Sent, string? SentAt, string? Channel, string? Notes)
{
    public static Submission Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.Submission);
        var root = document.RootElement;
        var status = CareersJson.Str(root, "status");
        if (status is not ("sent" or "not_sent"))
        {
            throw new FormatException($"submission status '{status}' is neither sent nor not_sent.");
        }

        return new Submission(status == "sent", CareersJson.Str(root, "sentAt"), CareersJson.Str(root, "channel"), CareersJson.Str(root, "notes"));
    }
}

/// <summary>
/// FR-389: the tracker's rule, pure. <c>application_record</c> is <c>applied</c> when the submission is <c>sent</c> (with
/// its <c>sentAt</c>), else <c>not_sent</c> (no <c>sentAt</c>); it carries the job's company and title, the posting URL
/// (the posting's <c>url</c>, else the job's <c>applyUrl</c>), the fit score and band, the channel and notes, and the run id.
/// A sent submission without <c>sentAt</c> throws <see cref="FormatException"/> (the schema requires it).
/// </summary>
public static class TrackRules
{
    public const string Applied = "applied";

    public const string NotSent = "not_sent";

    public static string Record(Guid runId, Job job, FitResult fit, JobPosting? posting, Submission submission)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(fit);
        ArgumentNullException.ThrowIfNull(submission);
        if (submission.Sent && submission.SentAt is null)
        {
            throw new FormatException("submission is sent but has no sentAt.");
        }

        var record = new JsonObject
        {
            ["status"] = submission.Sent ? Applied : NotSent,
            ["company"] = job.Company,
            ["title"] = job.Title,
        };
        if ((posting?.Url ?? job.ApplyUrl) is { } url)
        {
            record["url"] = url;
        }

        record["fitScore"] = fit.Score;
        record["band"] = fit.Band;
        if (submission.Sent)
        {
            record["sentAt"] = submission.SentAt;
        }

        if (submission.Channel is { } channel)
        {
            record["channel"] = channel;
        }

        if (submission.Notes is { } notes)
        {
            record["notes"] = notes;
        }

        record["runId"] = runId.ToString();
        return CareersJson.Write(record);
    }
}

/// <summary>FR-389: <c>careers.track</c>, the engine adapter of <see cref="TrackRules"/>. It runs once the run has its
/// <c>submission</c> (the stage requires the input), reads the run's <c>job</c>, <c>fit</c> and <c>job_posting</c>, and
/// completes with the <c>application_record</c> JSON as its output; the run then ends <c>completed</c>.</summary>
public sealed class TrackHandler(ICareersInputsSource inputs) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var job = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Job, cancellationToken).ConfigureAwait(false);
        var fit = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Fit, cancellationToken).ConfigureAwait(false);
        var posting = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.JobPosting, cancellationToken).ConfigureAwait(false);
        var submission = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Submission, cancellationToken).ConfigureAwait(false);
        var missing = job is null ? CareersArtifacts.Job : fit is null ? CareersArtifacts.Fit : submission is null ? CareersArtifacts.Submission : null;
        if (missing is not null)
        {
            return CareersHandlerResults.Failed($"careers.track: the run has no {missing}.");
        }

        try
        {
            return CareersHandlerResults.Completed(TrackRules.Record(
                context.RunId, Job.Read(job), FitResult.Read(fit), posting is null ? null : JobPosting.Read(posting), Submission.Read(submission)));
        }
        catch (FormatException e)
        {
            return CareersHandlerResults.Failed("careers.track: " + e.Message);
        }
    }
}

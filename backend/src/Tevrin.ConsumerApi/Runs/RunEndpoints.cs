using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Tevrin.ConsumerApi.Configuration;
using Tevrin.ConsumerApi.Errors;
using Tevrin.ConsumerApi.Security;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Platform.Domain.Runs;
using Tevrin.Platform.Runs;

namespace Tevrin.ConsumerApi.Runs;

/// <summary>
/// FR-492, FR-493 (1.0.0, M103): starting and reading an app's runs. Every route is decided by §4.111 first
/// (<see cref="ConsumerAuthorizationFilter"/>): a workflow route by its slug, a run route by the run's pack, and a run that
/// isn't in one of this app's workspaces is 404. The reads are the engine's (<see cref="PipelineRunReader"/>), without
/// host-only fields, prompts or tool request details. The actions are <see cref="RunActionEndpoints"/>.
/// </summary>
public static class RunEndpoints
{
    /// <summary>§4.113: the request header naming an idempotent start.</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>§4.113: <c>true</c> on a replayed start's 200.</summary>
    public const string IdempotencyReplayedHeader = "Idempotency-Replayed";

    public static RouteGroupBuilder MapRunEndpoints(this RouteGroupBuilder v1)
    {
        ArgumentNullException.ThrowIfNull(v1);
        var workflowRuns = v1.MapGroup("/workflows/{slug}/runs").WithTags("Runs")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        workflowRuns.MapPost("", StartRun)
            .WithName("StartRun")
            .Accepts<StartRunRequest>("application/json")
            .Produces<ConsumerRunDto>(StatusCodes.Status201Created)
            .Produces<ConsumerRunDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("FR-492: start a run in the subject's workspace (created on its first run) on the latest published version, or ?version in the body. "
                + "Idempotency-Key (1–128 visible ASCII): the same key and body within 24 hours return the first run with 200 and Idempotency-Replayed: true; another body is 409 IDEMPOTENCY_CONFLICT. "
                + "400 INPUT_INVALID or VALIDATION; 409 PROVIDER_NOT_CONFIGURED (the app has no usable LLM binding), SECRET_REQUIRED (secrets[] names what to provide), PACK_VERSION_UNAVAILABLE, RUN_ALREADY_ACTIVE; 429 QUOTA_EXCEEDED (reason: activeRuns, dailyRuns or workspaces) with Retry-After.");

        workflowRuns.MapGet("", ListRuns)
            .WithName("ListRuns")
            .Produces<ConsumerRunListDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("FR-493: this app's runs of the workflow, newest first, filtered by subject, status and pipeline id; cursor paging (limit 1–200, default 50).");

        var run = v1.MapGroup("/runs/{runId:guid}").WithTags("Runs")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        run.MapGet("", GetRun).WithName("GetRun").Produces<ConsumerRunDto>()
            .WithSummary("FR-493: one of this app's runs. 404 NOT_FOUND for a run that isn't in one of the app's workspaces.");
        run.MapGet("/stages", GetRunStages).WithName("GetRunStages").Produces<List<PipelineStageDto>>()
            .WithSummary("FR-493: the run's stages with their state and times.");
        run.MapGet("/timeline", GetRunTimeline).WithName("GetRunTimeline").Produces<PipelineTimelinePageDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("FR-493: the run's timeline, oldest first, cursor paging. An agent run shows its status, timings and output artifact only: never its prompt, model, tokens or tool requests.");
        run.MapGet("/artifacts", GetRunArtifacts).WithName("GetRunArtifacts").Produces<List<PipelineArtifactDto>>()
            .WithSummary("FR-493: the run's artifacts with their versions.");
        run.MapGet("/artifacts/{key}/versions/{version:int}", GetRunArtifactVersion).WithName("GetRunArtifactVersion").Produces<PipelineArtifactVersionDto>()
            .WithSummary("FR-493: one artifact version with its content.");
        run.MapGet("/gates", GetRunGates).WithName("GetRunGates").Produces<List<ConsumerGateDto>>()
            .WithSummary("FR-493, FR-494: the run's gates, pending and decided, with who decided (app:<clientId> and its label for an app's decision).");

        RunActionEndpoints.Map(run);
        return v1;
    }

    /// <summary>The app's caller for a route the filter resolved to a pack.</summary>
    internal static AppRunCaller? RunCaller(this HttpContext http)
    {
        var caller = http.Caller();
        return caller.PackId is { } packId && caller.Slug is { } slug
            ? new AppRunCaller(caller.App.Id, caller.App.ClientId, caller.App.OwnerUserId, packId, slug)
            : null;
    }

    /// <summary>The run, when the filter allowed the route (so it is in one of the app's workspaces).</summary>
    internal static async Task<PipelineRun?> RunAsync(this HttpContext http, Guid runId, PipelineRunReader reader, CancellationToken cancellationToken) =>
        http.RunCaller() is null ? null : await reader.FindRunAsync(runId, cancellationToken);

    internal static IResult RunNotFound() => ConsumerProblems.Problem(ErrorCodes.NotFound, "The run was not found.");

    private static async Task<IResult> StartRun(
        HttpContext http, AppRunStarter starter, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, IOptions<ConsumerLimitOptions> limits, CancellationToken cancellationToken)
    {
        if (http.RunCaller() is not { } caller)
        {
            return ConsumerProblems.Problem(ErrorCodes.NotFound, "The workflow was not found.");
        }

        // §4.113: requests compare by the SHA-256 of the raw body, so it is read as bytes (the host caps it at 1 MB).
        using var buffer = new MemoryStream();
        await http.Request.Body.CopyToAsync(buffer, cancellationToken);
        var body = buffer.ToArray();
        StartRunRequest? request;
        try
        {
            request = body.Length == 0 ? null : JsonSerializer.Deserialize<StartRunRequest>(body, json.Value.SerializerOptions);
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null)
        {
            return ConsumerProblems.FromError(new DomainError(ErrorCodes.Validation, "The body must be a JSON object: { pipeline, inputs?, approvalMode?, subject?, version? }."));
        }

        var key = http.Request.Headers.TryGetValue(IdempotencyKeyHeader, out var values) ? values.ToString() : null;
        var started = await starter.StartAsync(
            caller,
            new AppRunStartRequest(request.Pipeline, request.Inputs, request.ApprovalMode, request.Subject, request.Version, key, AppRunRules.RequestHash(body)),
            limits.Value.RunLimits(),
            cancellationToken);
        if (started.IsFailure)
        {
            return ConsumerProblems.FromError(started.Error!);
        }

        var dto = ConsumerRunDto.From(started.Value.Run);
        if (started.Value.Replayed)
        {
            http.Response.Headers[IdempotencyReplayedHeader] = "true";
            return TypedResults.Ok(dto);
        }

        return TypedResults.Created($"/v1/runs/{dto.Id}", dto);
    }

    private static async Task<IResult> ListRuns(
        HttpContext http, [FromQuery] string? subject, [FromQuery] string? status, [FromQuery] string? pipeline, [FromQuery] string? cursor, [FromQuery] int? limit,
        AppRunQueries queries, CancellationToken cancellationToken)
    {
        if (http.RunCaller() is not { } caller)
        {
            return ConsumerProblems.Problem(ErrorCodes.NotFound, "The workflow was not found.");
        }

        if (subject is not null && !AppRunRules.IsValidSubject(subject))
        {
            return Invalid("subject", "subject must be 1–128 characters of letters, digits and . _ : @ -");
        }

        GenericRunStatus? wanted = null;
        if (status is not null)
        {
            if (!EnumStrings.TryParse<GenericRunStatus>(status, out var parsed))
            {
                return Invalid("status", $"status must be one of: {string.Join(", ", EnumStrings.Values<GenericRunStatus>())}.");
            }

            wanted = parsed;
        }

        if (Page(cursor, limit, out var after, out var size) is { } bad)
        {
            return bad;
        }

        var page = await queries.ListAsync(
            caller.AppId, new AppRunFilter { PackId = caller.PackId, Subject = subject, Status = wanted, Pipeline = pipeline }, after, size, cancellationToken);
        return TypedResults.Ok(new ConsumerRunListDto([.. page.Items.Select(ConsumerRunDto.From)], page.NextCursor));
    }

    private static async Task<IResult> GetRun(Guid runId, HttpContext http, AppRunQueries queries, CancellationToken cancellationToken) =>
        http.RunCaller() is { } caller && await queries.FindAsync(caller.AppId, runId, cancellationToken) is { } run
            ? TypedResults.Ok(ConsumerRunDto.From(run))
            : RunNotFound();

    private static async Task<IResult> GetRunStages(Guid runId, HttpContext http, PipelineRunReader reader, CancellationToken cancellationToken) =>
        await http.RunAsync(runId, reader, cancellationToken) is { } run ? TypedResults.Ok(await reader.StagesAsync(run, cancellationToken)) : RunNotFound();

    private static async Task<IResult> GetRunTimeline(
        Guid runId, [FromQuery] string? cursor, [FromQuery] int? limit, HttpContext http, PipelineRunReader reader, PipelineTimelineReader timeline,
        CancellationToken cancellationToken)
    {
        if (await http.RunAsync(runId, reader, cancellationToken) is not { } run)
        {
            return RunNotFound();
        }

        var size = limit ?? RunTimeline.DefaultLimit;
        if (size is < 1 or > RunTimeline.MaxLimit)
        {
            return Invalid("limit", $"limit must be between 1 and {RunTimeline.MaxLimit}.");
        }

        var after = cursor is null ? null : RunTimeline.TryDecode(cursor);
        if (cursor is not null && after is null)
        {
            return Invalid("cursor", "cursor must be a nextCursor value from a previous page.");
        }

        return TypedResults.Ok(ConsumerTimeline.Sanitise(await timeline.PageAsync(run.Id, after, size, replay: false, cancellationToken)));
    }

    private static async Task<IResult> GetRunArtifacts(Guid runId, HttpContext http, PipelineRunReader reader, CancellationToken cancellationToken) =>
        await http.RunAsync(runId, reader, cancellationToken) is { } run ? TypedResults.Ok(await reader.ArtifactsAsync(run, cancellationToken)) : RunNotFound();

    private static async Task<IResult> GetRunArtifactVersion(
        Guid runId, string key, int version, HttpContext http, PipelineRunReader reader, CancellationToken cancellationToken)
    {
        if (await http.RunAsync(runId, reader, cancellationToken) is not { } run)
        {
            return RunNotFound();
        }

        return await reader.ArtifactVersionAsync(run, key, version, cancellationToken) is { } found
            ? TypedResults.Ok(found with { CreatedBy = null })
            : ConsumerProblems.Problem(ErrorCodes.NotFound, "The artifact version was not found in this run.");
    }

    private static async Task<IResult> GetRunGates(Guid runId, HttpContext http, PipelineRunReader reader, CancellationToken cancellationToken) =>
        await http.RunAsync(runId, reader, cancellationToken) is { } run
            ? TypedResults.Ok((await reader.GatesAsync(run, cancellationToken)).Select(ConsumerGateDto.From).ToList())
            : RunNotFound();

    internal static IResult Invalid(string field, string message) =>
        ConsumerProblems.FromError(new DomainError(ErrorCodes.Validation, message) { Field = field });

    /// <summary>A run list's <c>cursor</c> (a run id from <c>nextCursor</c>) and <c>limit</c> (1–200, default 50).</summary>
    private static IResult? Page(string? cursor, int? limit, out Guid? after, out int size)
    {
        after = null;
        size = limit ?? AppRunQueries.DefaultPageSize;
        if (size is < 1 or > AppRunQueries.MaxPageSize)
        {
            return Invalid("limit", $"limit must be between 1 and {AppRunQueries.MaxPageSize}.");
        }

        if (cursor is null)
        {
            return null;
        }

        if (!Guid.TryParse(cursor, out var id))
        {
            return Invalid("cursor", "cursor must be a nextCursor value from a previous page.");
        }

        after = id;
        return null;
    }
}

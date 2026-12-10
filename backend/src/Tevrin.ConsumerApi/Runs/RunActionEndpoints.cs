using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tevrin.ConsumerApi.Errors;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Runs;
using Tevrin.Platform.Runs;

namespace Tevrin.ConsumerApi.Runs;

/// <summary>
/// FR-494 (1.0.0, M103): what an app does to its runs, through the engine's run control (<see cref="EngineRunControl"/>)
/// and its errors: gate decisions (recorded with the actor <c>app:&lt;clientId&gt;</c> and the app's <c>decidedBy</c> label,
/// and audited as <c>GATE_APPROVED</c>/<c>GATE_REJECTED</c>), inputs, cancelling, and outcome scores.
/// </summary>
public static class RunActionEndpoints
{
    internal static void Map(RouteGroupBuilder run)
    {
        run.MapPost("/gates/{gateId:guid}/approve", ApproveRunGate).WithName("ApproveRunGate")
            .Produces<ConsumerGateDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("FR-494: approve a pending gate ({ comment?, choice?, decidedBy? }; choice is a variant_select gate's variant). The run continues. 409 GATE_NOT_PENDING, RUN_NOT_ACTIVE; 400 VARIANT_CHOICE_INVALID or VALIDATION.");
        run.MapPost("/gates/{gateId:guid}/reject", RejectRunGate).WithName("RejectRunGate")
            .Produces<ConsumerGateDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("FR-494: reject a pending gate ({ comment?, decidedBy? }); the stage's on_reject applies, or the run fails. 409 GATE_NOT_PENDING, RUN_NOT_ACTIVE; 400 INVALID_DECISION or VALIDATION.");
        run.MapPost("/inputs/{artifactKey}", SubmitRunInput).WithName("SubmitRunInput")
            .Produces<ConsumerRunDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("FR-494: give an input the run is waiting on ({ value }), checked against its JSON Schema. 400 INPUT_INVALID; 409 RUN_NOT_ACTIVE.");
        run.MapPost("/cancel", CancelRun).WithName("CancelRun")
            .Produces<ConsumerRunDto>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("FR-494: cancel the run (its pending gates and queued work end). 409 RUN_NOT_ACTIVE for a finished run.");
        run.MapGet("/outcomes", ListRunOutcomes).WithName("ListRunOutcomes")
            .Produces<List<OutcomeScoreDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("FR-493: the run's outcome scores, filtered by agentRunId or by artifactKey (and version, variant).");
        run.MapPost("/outcomes", CreateRunOutcome).WithName("CreateRunOutcome")
            .Produces<OutcomeScoreDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("FR-494: record an outcome score for the run (a declared metric or a free-form one with its target). 409 OUTCOME_TARGET_MISSING.");
    }

    private static Task<IResult> ApproveRunGate(
        Guid runId, Guid gateId, DecideGateRequest? request, HttpContext http, PipelineRunReader reader, EngineRunControl control, TevrinDbContext db,
        TimeProvider time, CancellationToken cancellationToken) =>
        DecideAsync(runId, gateId, request, approve: true, http, reader, control, db, time, cancellationToken);

    private static Task<IResult> RejectRunGate(
        Guid runId, Guid gateId, DecideGateRequest? request, HttpContext http, PipelineRunReader reader, EngineRunControl control, TevrinDbContext db,
        TimeProvider time, CancellationToken cancellationToken) =>
        DecideAsync(runId, gateId, request, approve: false, http, reader, control, db, time, cancellationToken);

    private static async Task<IResult> DecideAsync(
        Guid runId, Guid gateId, DecideGateRequest? request, bool approve, HttpContext http, PipelineRunReader reader, EngineRunControl control,
        TevrinDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        request ??= new DecideGateRequest(null, null, null);
        if (request.Comment is { Length: > DecidePipelineGateRequest.CommentMaxLength })
        {
            return RunEndpoints.Invalid("comment", $"comment must be at most {DecidePipelineGateRequest.CommentMaxLength} characters.");
        }

        if (request.Choice is { Length: > DecidePipelineGateRequest.ChoiceMaxLength })
        {
            return RunEndpoints.Invalid("choice", $"choice must be at most {DecidePipelineGateRequest.ChoiceMaxLength} characters.");
        }

        var label = AppRunRules.DecidedBy(request.DecidedBy);
        if (label.IsFailure)
        {
            return ConsumerProblems.FromError(label.Error!);
        }

        if (http.RunCaller() is not { } caller || await control.FindAsync(runId, cancellationToken) is not { } run)
        {
            return RunEndpoints.RunNotFound();
        }

        if (!await db.ApprovalGates.AsNoTracking().AnyAsync(g => g.Id == gateId && g.PipelineRunId == run.Id, cancellationToken))
        {
            return ConsumerProblems.Problem(ErrorCodes.NotFound, "The gate was not found in this run.");
        }

        if (await reader.DefinitionAsync(run, cancellationToken) is not { Available: true })
        {
            return ConsumerProblems.FromError(new DomainError(EngineErrorCodes.DefinitionUnavailable, "This run uses a pipeline definition this version of Tevrin can't run."));
        }

        // FR-494: the decision and its audit event (which the live relay carries to the owner's open pages, FR-499) commit
        // together or not at all: the engine's save runs inside this transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var decision = new EngineGateDecision(null, request.Comment) { Choice = approve ? request.Choice : null, Actor = caller.Actor, Label = label.Value };
        var decided = approve
            ? await control.ApproveGateAsync(run, gateId, decision, cancellationToken)
            : await control.RejectGateAsync(run, gateId, decision, cancellationToken);
        if (decided.IsFailure)
        {
            return ConsumerProblems.FromError(decided.Error!);
        }

        var gate = decided.Value;
        db.AddEvent(
            approve ? EventTypes.GateApproved : EventTypes.GateRejected,
            run.ProjectId,
            new { gateId = gate.Id, type = gate.Type, comment = gate.Comment, decidedBy = label.Value, runId = run.Id },
            caller.Actor,
            time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var dtos = await reader.ToGateDtosAsync([gate], cancellationToken);
        return TypedResults.Ok(ConsumerGateDto.From(dtos[0]));
    }

    private static async Task<IResult> SubmitRunInput(
        Guid runId, string artifactKey, SubmitRunInputRequest request, HttpContext http, EngineRunControl control, AppRunQueries queries,
        CancellationToken cancellationToken)
    {
        if (http.RunCaller() is not { } caller || await control.FindAsync(runId, cancellationToken) is not { } run)
        {
            return RunEndpoints.RunNotFound();
        }

        var submitted = await control.SubmitInputAsync(run, artifactKey, request.Value, null, cancellationToken);
        return submitted.IsFailure ? ConsumerProblems.FromError(submitted.Error!) : await RunAsync(caller.AppId, runId, queries, cancellationToken);
    }

    private static async Task<IResult> CancelRun(Guid runId, HttpContext http, EngineRunControl control, AppRunQueries queries, CancellationToken cancellationToken)
    {
        if (http.RunCaller() is not { } caller || await control.FindAsync(runId, cancellationToken) is not { } run)
        {
            return RunEndpoints.RunNotFound();
        }

        var cancelled = await control.CancelAsync(run, cancellationToken);
        return cancelled.IsFailure ? ConsumerProblems.FromError(cancelled.Error!) : await RunAsync(caller.AppId, runId, queries, cancellationToken);
    }

    private static async Task<IResult> ListRunOutcomes(
        Guid runId, [FromQuery] Guid? agentRunId, [FromQuery] string? artifactKey, [FromQuery] int? version, [FromQuery] string? variant,
        HttpContext http, PipelineRunReader reader, PipelineRunOutcomes outcomes, CancellationToken cancellationToken)
    {
        if (await http.RunAsync(runId, reader, cancellationToken) is not { } run)
        {
            return RunEndpoints.RunNotFound();
        }

        var listed = await outcomes.ListAsync(run, agentRunId, artifactKey, version, variant, cancellationToken);
        return listed.IsFailure ? ConsumerProblems.FromError(listed.Error!) : TypedResults.Ok(listed.Value.Select(s => s with { CreatedBy = null }).ToList());
    }

    private static async Task<IResult> CreateRunOutcome(
        Guid runId, CreateOutcomeScoreRequest request, HttpContext http, PipelineRunReader reader, PipelineRunOutcomes outcomes, CancellationToken cancellationToken)
    {
        if (await http.RunAsync(runId, reader, cancellationToken) is not { } run)
        {
            return RunEndpoints.RunNotFound();
        }

        var created = await outcomes.CreateAsync(run, request, null, cancellationToken);
        return created.IsFailure
            ? ConsumerProblems.FromError(created.Error!)
            : TypedResults.Created($"/v1/runs/{run.Id}/outcomes", created.Value with { CreatedBy = null });
    }

    private static async Task<IResult> RunAsync(Guid appId, Guid runId, AppRunQueries queries, CancellationToken cancellationToken) =>
        await queries.FindAsync(appId, runId, cancellationToken) is { } view ? TypedResults.Ok(ConsumerRunDto.From(view)) : RunEndpoints.RunNotFound();
}

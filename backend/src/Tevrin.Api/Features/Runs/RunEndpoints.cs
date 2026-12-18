using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Agents;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Versions;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Access;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Runs;

/// <summary>FR-23: a project's agent runs (§6 <c>/api/projects/:id/runs[/:runId]</c>), for members. Read-only: runs are started by background jobs.</summary>
public static class RunEndpoints
{
    /// <summary>Longest output text returned by the detail endpoint.</summary>
    public const int MaxOutputLength = 200_000;

    public static IEndpointRouteBuilder MapRunEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects/{id:guid}/runs").ForSdlcProjectsOnly() // FR-442
            .WithTags("Runs")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", ListRuns)
            .WithName("ListRuns")
            .WithSummary("The project's agent runs, newest first, paged, optionally filtered by agent (members).")
            .Produces<PagedResult<AgentRunDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{runId:guid}", GetRun)
            .WithName("GetRun")
            .WithSummary("One agent run with its output (members). 404 NOT_FOUND for a run of another project.")
            .Produces<AgentRunDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Results<Ok<PagedResult<AgentRunDto>>, ValidationProblem, ProblemHttpResult>> ListRuns(
        Guid id,
        IProjectAccess access,
        TevrinDbContext db,
        CancellationToken cancellationToken,
        [WireEnum(typeof(SdlcAgents))] string? agent = null,
        [Range(1, int.MaxValue)] int page = 1,
        [Range(1, ProjectLimits.MaxPageLimit)] int limit = 20,
        Guid? releaseVersionId = null)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        // §6 Notes: runs of one release version (default: the version in development, else the latest released).
        var scope = await ReleaseVersionScope.ResolveAsync(db, id, releaseVersionId, cancellationToken);
        if (scope.IsFailure)
        {
            return ApiProblems.FromError(scope.Error!);
        }

        var versionId = scope.Value;
        var query = db.AgentRuns.AsNoTracking().Where(r => r.ProjectId == id && r.ReleaseVersionId == versionId);
        if (agent is not null)
        {
            var wanted = SdlcAgents.Parse(agent);
            query = query.Where(r => r.Agent == wanted);
        }

        var total = await query.CountAsync(cancellationToken);
        var skip = (long)(page - 1) * limit;
        if (skip >= total)
        {
            return TypedResults.Ok(new PagedResult<AgentRunDto>([], page, limit, total));
        }

        // Output (possibly large) isn't loaded for the list.
        var runs = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((int)skip)
            .Take(limit)
            .Select(r => new AgentRun
            {
                Id = r.Id,
                ProjectId = r.ProjectId,
                ReleaseVersionId = r.ReleaseVersionId,
                Agent = r.Agent,
                Stage = r.Stage,
                StepId = r.StepId,
                Provider = r.Provider,
                Model = r.Model,
                PromptVersion = r.PromptVersion,
                AgentKey = r.AgentKey,
                PresetId = r.PresetId,
                PresetVersion = r.PresetVersion,
                ToolCalls = r.ToolCalls,
                InputArtifacts = r.InputArtifacts,
                UserFeedback = r.UserFeedback,
                Status = r.Status,
                Attempts = r.Attempts,
                InputTokens = r.InputTokens,
                CachedInputTokens = r.CachedInputTokens,
                CacheWriteTokens = r.CacheWriteTokens,
                OutputTokens = r.OutputTokens,
                CostEstimate = r.CostEstimate,
                DurationMs = r.DurationMs,
                Error = r.Error,
                CreatedAt = r.CreatedAt,
                CompletedAt = r.CompletedAt,
                CredentialId = r.CredentialId,
            })
            .ToListAsync(cancellationToken);
        var checkpoints = await CheckpointsAsync(db, [.. runs.Select(r => r.Id)], cancellationToken);
        var labels = await CredentialLabelsAsync(db, [.. runs.Select(r => r.CredentialId).OfType<Guid>()], cancellationToken);
        var legacy = await LegacyAgentKeysAsync(db, [.. runs.Select(r => r.StepId).OfType<Guid>()], cancellationToken);
        return TypedResults.Ok(new PagedResult<AgentRunDto>(
            [.. runs.Select(r => ToDto(r, checkpoints.GetValueOrDefault(r.Id), r.CredentialId is { } c ? labels.GetValueOrDefault(c) : null, r.StepId is { } s ? legacy.GetValueOrDefault(s) : null))],
            page,
            limit,
            total));
    }

    private static async Task<Results<Ok<AgentRunDetailDto>, ProblemHttpResult>> GetRun(
        Guid id,
        Guid runId,
        IProjectAccess access,
        TevrinDbContext db,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var run = await db.AgentRuns.AsNoTracking()
            .Where(r => r.Id == runId && r.ProjectId == id)
            .Select(AgentRunProjections.WithoutInput)
            .FirstOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            return ApiProblems.NotFound("The agent run was not found.");
        }

        var stored = SdlcAgentRuns.ReadOutput(run.Output);
        var text = stored?.Text ?? run.Output;
        var truncated = text is { Length: > MaxOutputLength };
        var label = run.CredentialId is { } credentialId
            ? (await CredentialLabelsAsync(db, [credentialId], cancellationToken)).GetValueOrDefault(credentialId)
            : null;
        var legacyKey = run.StepId is { } stepId ? (await LegacyAgentKeysAsync(db, [stepId], cancellationToken)).GetValueOrDefault(stepId) : null;
        var r = ToDto(run, (await CheckpointsAsync(db, [run.Id], cancellationToken)).GetValueOrDefault(run.Id), label, legacyKey);
        return TypedResults.Ok(new AgentRunDetailDto(
            r.Id, r.ReleaseVersionId, r.Agent, r.Phase, r.StepId, r.Provider, r.Model, r.PromptVersion, r.InputArtifacts, r.UserFeedback, r.Status,
            r.Attempts, r.InputTokens, r.OutputTokens, r.CostEstimate, r.DurationMs, r.Error, r.CreatedAt, r.CompletedAt,
            truncated ? text![..MaxOutputLength] : text,
            truncated,
            r.Checkpoint,
            r.AgentKey,
            r.PresetId,
            r.PresetVersion,
            r.ToolCallCount,
            r.CredentialLabel,
            Execution.ExecutionRunReader.ToolCalls(run.ToolCalls),
            stored?.Warnings ?? [],
            stored?.Continuations,
            stored?.MaxOutputTokens,
            r.LegacyAgentKey,
            r.Usage));
    }

    /// <summary>
    /// The checkpoint each run ran at, derived on read (no column): that of the artifact the run produced, else of the
    /// compliance report it wrote. Runs that produced neither (e.g. Code Generator step runs; steps carry no checkpoint)
    /// are left out and read as <c>null</c>. Two queries for any number of runs.
    /// </summary>
    public static async Task<Dictionary<Guid, int?>> CheckpointsAsync(TevrinDbContext db, IReadOnlyList<Guid> runIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(runIds);
        if (runIds.Count == 0)
        {
            return [];
        }

        var fromArtifacts = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.AgentRunId != null && runIds.Contains(a.AgentRunId.Value))
            .GroupBy(a => a.AgentRunId!.Value)
            .Select(g => new { RunId = g.Key, Checkpoint = g.Min(a => a.CheckpointAtCreation) })
            .ToListAsync(cancellationToken);
        var fromReports = await db.ComplianceReports.AsNoTracking()
            .Where(r => runIds.Contains(r.AgentRunId))
            .GroupBy(r => r.AgentRunId)
            .Select(g => new { RunId = g.Key, Checkpoint = g.Min(r => r.Checkpoint) })
            .ToListAsync(cancellationToken);
        var result = fromReports.ToDictionary(x => x.RunId, x => (int?)x.Checkpoint);
        foreach (var produced in fromArtifacts)
        {
            result[produced.RunId] = produced.Checkpoint;
        }

        return result;
    }

    /// <summary>
    /// FR-79: the display name (<c>Label (••••a1b2)</c>) of the connections that paid for runs. A deleted connection has
    /// none (its runs' <c>credential_id</c> is set null). Never the key.
    /// </summary>
    public static async Task<Dictionary<Guid, string>> CredentialLabelsAsync(TevrinDbContext db, IReadOnlyList<Guid> credentialIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(credentialIds);
        if (credentialIds.Count == 0)
        {
            return [];
        }

        var ids = credentialIds.Distinct().ToList();
        var rows = await db.LlmCredentials.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Label, c.Last4 })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(c => c.Id, c => LlmConnectionRules.DisplayName(c.Label, c.Last4));
    }

    /// <summary>
    /// §4.23, FR-129: the 0.2.0 agent key each step was planned with (<c>legacy_agent_key</c>), for the runs of those steps
    /// (derived on read, no run column). Steps without one are left out.
    /// </summary>
    public static async Task<Dictionary<Guid, string>> LegacyAgentKeysAsync(TevrinDbContext db, IReadOnlyList<Guid> stepIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(stepIds);
        if (stepIds.Count == 0)
        {
            return [];
        }

        var ids = stepIds.Distinct().ToList();
        var rows = await db.ExecutionSteps.AsNoTracking()
            .Where(s => ids.Contains(s.Id) && s.LegacyAgentKey != null)
            .Select(s => new { s.Id, s.LegacyAgentKey })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(s => s.Id, s => s.LegacyAgentKey!);
    }

    private static AgentRunDto ToDto(AgentRun r, int? checkpoint, string? credentialLabel, string? legacyAgentKey) => new(
        r.Id,
        r.ReleaseVersionId,
        r.Agent,
        SdlcStages.PhaseOf(r.Stage),
        r.StepId,
        r.Provider,
        r.Model,
        r.PromptVersion,
        [.. r.InputArtifacts.Select(a => new RunInputArtifactDto(a.Type, a.Version))],
        r.UserFeedback,
        r.Status,
        r.Attempts,
        r.InputTokens,
        r.OutputTokens,
        r.CostEstimate ?? 0m,
        r.DurationMs,
        r.Error,
        r.CreatedAt,
        r.CompletedAt,
        checkpoint,
        r.AgentKey,
        r.PresetId,
        r.PresetVersion,
        ToolCallCount(r.ToolCalls),
        credentialLabel,
        legacyAgentKey,
        Tevrin.Engine.Api.AgentRunUsageDto.Of(r));

    /// <summary>FR-71: the number of entries in the run's tool-call JSON array (0 when it isn't one).</summary>
    public static int ToolCallCount(string? toolCalls)
    {
        if (string.IsNullOrWhiteSpace(toolCalls))
        {
            return 0;
        }

        try
        {
            using var doc = JsonDocument.Parse(toolCalls);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }
}

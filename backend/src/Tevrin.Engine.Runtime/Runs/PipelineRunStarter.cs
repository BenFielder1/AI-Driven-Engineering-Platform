using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-331: a request to start a run of <paramref name="PipelineId"/> in <paramref name="ProjectId"/>.
/// <paramref name="ProjectApprovalMode"/> is the project's mode (the default); <paramref name="Inputs"/> are input
/// artifacts by key; <paramref name="UserId"/> is who started it (<c>null</c> for a trigger).
/// </summary>
public sealed record StartPipelineRun(
    Guid ProjectId,
    string PipelineId,
    ApprovalMode? ApprovalMode,
    ApprovalMode ProjectApprovalMode,
    IReadOnlyDictionary<string, JsonElement>? Inputs,
    Guid? UserId)
{
    /// <summary>FR-492 (1.0.0): a run of a published user pack version (an app's run): the stored version it pins and that
    /// version, loaded. <see cref="PipelineId"/> is then a key of the version (its snapshot id, D-1.0.0-60), and the
    /// project's own user pack isn't consulted. The host has checked the pack against the project.</summary>
    public PinnedPackVersion? Pinned { get; init; }

    /// <summary>FR-492: runs inside the start's transaction, after the open-run check and before the save, with the new
    /// (added, unsaved) run: the host adds rows that must commit with it, or refuses the start (the transaction rolls
    /// back and nothing is saved).</summary>
    public Func<PipelineRun, CancellationToken, Task<DomainError?>>? BeforeSave { get; init; }
}

/// <summary>FR-492: a published user pack version a run pins (its <c>pack_versions</c> id and the loaded version).</summary>
public sealed record PinnedPackVersion(Guid VersionId, UserPackVersion Version);

/// <summary>
/// FR-331, D-0.8.0-18: starts engine-controlled runs, for the start endpoint and (from step c) schedule and webhook
/// triggers. The open-run check and the insert run in one transaction under a transaction-scoped advisory lock on
/// (project, pipeline) (<see cref="RunStartLock"/>), so two concurrent starts give one run. FR-443: the kind rule is
/// checked through the host's <see cref="IProjectPackBindings"/> (when it registers one) for every start. FR-466 (1.0.0): a
/// pipeline id no pack registers is looked up in the project's own user pack (<see cref="UserPackRuns"/>): a draft run.
/// </summary>
public sealed class PipelineRunStarter(
    IEngineDbContext db,
    PipelineRegistry registry,
    ArtifactSchemas schemas,
    JobEnqueuer jobs,
    TimeProvider time,
    IProjectPackBindings? bindings = null,
    UserPackRuns? userPacks = null,
    Llm.ILlmStartCheck? llmCheck = null)
{
    /// <summary>
    /// Creates the run (no subject, pinned to the pipeline's current definition hash, at its first start stage, checkpoint 1),
    /// pins the newest locked version of each project-scope artifact (FR-352), stores each input as version 1 of its
    /// artifact (locked, owned by the run) and queues the driver. Errors:
    /// <c>NOT_FOUND</c> (unknown pipeline), <c>PROJECT_KIND_MISMATCH</c> (FR-443), <c>RUN_CONTROLLED_BY_HOST</c>,
    /// <c>VALIDATION</c> (undeclared input key or approval
    /// mode the definition doesn't offer), <c>INPUT_INVALID</c> (details: the failing paths), <c>RUN_ALREADY_ACTIVE</c>,
    /// <c>SOURCE_ARTIFACT_MISSING</c> (a project-scope artifact has no locked version), FR-610: <c>PROVIDER_NOT_CONFIGURED</c>
    /// or <c>MODEL_UNAVAILABLE</c> (the host's <see cref="Llm.ILlmStartCheck"/>).
    /// </summary>
    public async Task<Result<PipelineRun>> StartAsync(StartPipelineRun request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        LoadedPipelineDefinition loaded;
        UserPackDraftRun? draft = null;
        if (request.Pinned is { } pinned)
        {
            // FR-492: an app's run of a published version; its pipeline id is a key of that version only.
            if (!pinned.Version.Pipelines.TryGetValue(request.PipelineId, out var published) || published.Definition is null)
            {
                return Result.Failure<PipelineRun>(new DomainError(EngineErrorCodes.NotFound, $"Pipeline '{request.PipelineId}' was not found."));
            }

            loaded = published;
        }
        else if (userPacks is not null && await userPacks.PrepareOwnAsync(request.ProjectId, request.PipelineId, cancellationToken) is { } own)
        {
            // FR-466: a pipeline of the project's own user pack, compiled now (PACK_INVALID with every diagnostic). FR-624
            // (1.1.0, amending §4.105): it is looked up first and only for its project, so a project copy of an official
            // pack runs its copy under the official pipeline id, and every other project runs the registered definition.
            if (own.IsFailure)
            {
                return Result.Failure<PipelineRun>(own.Error!);
            }

            draft = own.Value;
            loaded = draft.Pipeline;
        }
        else if (registry.TryGet(request.PipelineId, out var registered) && registered.Definition is not null)
        {
            loaded = registered;

            // FR-443: before the run-control check, so the SDLC pipeline on an engine project is a kind mismatch (and an
            // official pipeline on a user pack's project).
            if (await ProjectKindCheck.CheckAsync(bindings, request.ProjectId, loaded, cancellationToken) is { } mismatch)
            {
                return Result.Failure<PipelineRun>(mismatch);
            }
        }
        else
        {
            return Result.Failure<PipelineRun>(new DomainError(EngineErrorCodes.NotFound, $"Pipeline '{request.PipelineId}' was not found."));
        }

        var definition = loaded.Definition!;

        if (loaded.RunControl == RunControl.Host)
        {
            return Result.Failure<PipelineRun>(RunControlErrors.ControlledByHost());
        }

        var contents = new List<(ArtifactDefinition Artifact, string Content)>();
        foreach (var (key, value) in request.Inputs ?? new Dictionary<string, JsonElement>())
        {
            if (definition.FindArtifact(key) is not { Input: true } artifact)
            {
                return Result.Failure<PipelineRun>(new DomainError(EngineErrorCodes.Validation, $"'{key}' is not an input of this pipeline.") { Field = $"inputs.{key}" });
            }

            var content = RunInputs.Content(artifact, value, loaded.PackId, schemas);
            if (content.IsFailure)
            {
                return Result.Failure<PipelineRun>(content.Error!);
            }

            contents.Add((artifact, content.Value));
        }

        var mode = RunInputs.ApprovalModeOf(definition, request.ApprovalMode, request.ProjectApprovalMode);
        if (mode is null)
        {
            return Result.Failure<PipelineRun>(new DomainError(EngineErrorCodes.Validation, "This pipeline doesn't offer that approval mode.") { Field = "approvalMode" });
        }

        // FR-610: an agent whose own provider has no usable connection, or a retired model, refuses the start.
        if (llmCheck is not null && await llmCheck.CheckAsync(request.ProjectId, definition, cancellationToken) is { } llmRefused)
        {
            return Result.Failure<PipelineRun>(llmRefused);
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockKey = RunStartLock.Key(request.ProjectId, request.PipelineId);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey})", cancellationToken);

        var pipelineId = request.PipelineId;
        var hasOpenRun = await db.PipelineRuns.AsNoTracking().AnyAsync(
            r => r.ProjectId == request.ProjectId && r.PipelineId == pipelineId
                && r.Status != GenericRunStatus.Completed && r.Status != GenericRunStatus.Failed && r.Status != GenericRunStatus.Cancelled,
            cancellationToken);
        if (!PipelineRunRules.MayStart(definition.Concurrency, hasOpenRun))
        {
            return Result.Failure<PipelineRun>(new DomainError(
                EngineErrorCodes.RunAlreadyActive, "This project already has a run in progress for this pipeline."));
        }

        // FR-352, §4.76: pin the newest locked version of each project-scope artifact, inside the lock so a version
        // locked from now on belongs to the next run.
        var pins = await ProjectArtifacts.PinsAsync(db, request.ProjectId, definition, cancellationToken);
        if (pins.IsFailure)
        {
            return Result.Failure<PipelineRun>(pins.Error!);
        }

        await StoredDefinitions.StoreForEngineAsync(db, loaded, now, cancellationToken);

        // FR-463, FR-464: a draft run pins its snapshot, stored as a draft version when its hash isn't yet; FR-492: an app's
        // run pins the published version it was given.
        Guid? packVersionId = request.Pinned?.VersionId
            ?? (draft is null ? null : await userPacks!.StoreDraftAsync(draft, now, cancellationToken));
        var state = PipelineStateMachine.Start(definition, definition.Start[0]);
        var run = new PipelineRun
        {
            ProjectId = request.ProjectId,
            PipelineId = request.PipelineId,
            DefinitionHash = loaded.Hash!,
            SubjectId = null,
            CurrentStage = state.Stage,
            PackStatus = state.PackStatus,
            Status = GenericRunStatus.Active,
            Checkpoint = state.Checkpoint,
            ApprovalMode = mode.Value,
            Iterations = state.Iterations,
            PinnedArtifacts = pins.Value,
            StartedAt = now,
            PackVersionId = packVersionId,
        };
        db.PipelineRuns.Add(run);
        foreach (var (artifact, content) in contents)
        {
            db.Artifacts.Add(RunInputs.Version(run, artifact.Key, 1, null, content, request.UserId, now));
        }

        var execution = await StageExecutionWriter.EnterAsync(db, run.Id, state.Stage, state.Checkpoint, PipelineTransitionKinds.Start, now, cancellationToken);
        EngineRunMoves.QueueDriver(jobs, run, execution.Id, now);
        if (request.BeforeSave is { } beforeSave && await beforeSave(run, cancellationToken) is { } refused)
        {
            return Result.Failure<PipelineRun>(refused);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(run);
    }
}

/// <summary>FR-331, FR-335: input artifacts: their content checked against the artifact's schema, and new versions.</summary>
public static class RunInputs
{
    /// <summary>
    /// The stored content of an input: for a JSON artifact the value's JSON, checked against its schema (failures:
    /// <c>INPUT_INVALID</c>, each failing path in the details as <c>&lt;pointer&gt;: &lt;message&gt;</c>); for a Markdown
    /// artifact the value must be a string.
    /// </summary>
    public static Result<string> Content(ArtifactDefinition artifact, JsonElement value, string packId, ArtifactSchemas schemas)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentNullException.ThrowIfNull(schemas);
        if (artifact.Format == ArtifactFormat.Markdown)
        {
            return value.ValueKind == JsonValueKind.String
                ? Result.Success(value.GetString()!)
                : Result.Failure<string>(Invalid(artifact, ["/: The input must be a string of Markdown."]));
        }

        var content = value.GetRawText();
        if (artifact.Schema is { } schema)
        {
            var findings = schemas.Validate(packId, schema, content);
            if (findings.Count > 0)
            {
                return Result.Failure<string>(Invalid(artifact, [.. findings.Select(f => $"{f.Path}: {f.Message}")]));
            }
        }

        return Result.Success(content);
    }

    /// <summary>
    /// FR-331: the run's approval mode: the requested one, else the project's, else the definition's default. A requested
    /// mode the definition doesn't list gives <c>null</c>; the project's mode falls back to the definition's default (or
    /// first) when the definition doesn't list it.
    /// </summary>
    public static ApprovalMode? ApprovalModeOf(PipelineDefinition definition, ApprovalMode? requested, ApprovalMode projectMode)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var offered = definition.ApprovalModes;
        if (requested is { } chosen)
        {
            return offered.Count == 0 || offered.Contains(chosen) ? chosen : null;
        }

        if (offered.Count == 0 || offered.Contains(projectMode))
        {
            return projectMode;
        }

        return definition.DefaultApprovalMode ?? offered[0];
    }

    /// <summary>A locked version of input <paramref name="key"/> owned by <paramref name="run"/> (no subject: the run alone).</summary>
    public static Artifact Version(PipelineRun run, string key, int version, int? parent, string content, Guid? userId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        return new Artifact
        {
            ProjectId = run.ProjectId,
            Type = key,
            Version = version,
            ParentVersion = parent,
            Content = content,
            ContentHash = ContentHash.Compute(content),
            Status = ArtifactStatus.Locked,
            CheckpointAtCreation = run.Checkpoint,
            ReleaseVersionId = AgentStageScope.ReleaseVersionOf(run),
            PipelineRunId = run.Id,
            CreatedByUserId = userId,
            ApprovedBy = userId,
            ApprovedAt = now,
            CreatedAt = now,
        };
    }

    private static DomainError Invalid(ArtifactDefinition artifact, IReadOnlyList<string> details) =>
        new(EngineErrorCodes.InputInvalid, $"The {artifact.Title} input doesn't match its schema.") { Details = details };
}

/// <summary>FR-330, FR-333: the run-control errors.</summary>
public static class RunControlErrors
{
    public static DomainError ControlledByHost() =>
        new(EngineErrorCodes.RunControlledByHost, "This pipeline is run from its own pages, not from here.");

    public static DomainError NotActive() =>
        new(EngineErrorCodes.RunNotActive, "This run has already finished.");
}

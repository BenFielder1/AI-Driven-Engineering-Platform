using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Apps;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Apps;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Domain.Runs;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Runs;

/// <summary>
/// FR-492, FR-497, FR-524, §4.112, §4.113 (1.0.0, M103): starts an app's run. In order: the idempotency key (a replay
/// returns the first run, a different body 409 <c>IDEMPOTENCY_CONFLICT</c>), the subject, the version
/// (<c>PACK_VERSION_UNAVAILABLE</c>), the pipeline, the inputs (<c>INPUT_INVALID</c>) and approval mode, the LLM binding
/// (<c>PROVIDER_NOT_CONFIGURED</c>), the secrets the pipeline can reach (<c>SECRET_REQUIRED</c> with <c>secrets[]</c>) and a
/// first look at the quotas, all before any workspace or run exists. Then the workspace (created on the subject's first run,
/// its own quota), then the engine's start, whose transaction re-checks the run quotas under the app's row lock and writes
/// the idempotency key and <c>APP_RUN_STARTED</c> with the run.
/// </summary>
public sealed class AppRunStarter(
    TevrinDbContext db,
    PipelineRunStarter starter,
    PipelineRegistryHost registry,
    UserPackRuns userPacks,
    PackVersionResolver versions,
    ArtifactSchemas schemas,
    AppWorkspaces workspaces,
    AppRunQueries queries,
    AppLlmProviders providers,
    TimeProvider time)
{
    public async Task<Result<AppRunStartResult>> StartAsync(AppRunCaller caller, AppRunStartRequest request, AppRunLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(limits);

        // §4.113: a key used in the last 24 hours replays its run or conflicts, before anything else is checked.
        if (request.IdempotencyKey is { } key)
        {
            if (AppRunRules.CheckIdempotencyKey(key) is { } badKey)
            {
                return Fail(badKey);
            }

            if (await ReplayAsync(caller, key, request.RequestHash, cancellationToken) is { } earlier)
            {
                return earlier;
            }
        }

        var subject = AppRunRules.Subject(request.Subject);
        if (subject.IsFailure)
        {
            return Fail(subject.Error!);
        }

        var target = await TargetAsync(caller, request, cancellationToken);
        if (target.IsFailure)
        {
            return Fail(target.Error!);
        }

        var (pipelineKey, loaded, pinned) = target.Value;
        if (CheckInputs(loaded, request) is { } invalid)
        {
            return Fail(invalid);
        }

        if (await CheckLlmAsync(caller, cancellationToken) is { } noLlm)
        {
            return Fail(noLlm);
        }

        if (pinned is not null && await CheckSecretsAsync(caller, loaded, pinned.Version, cancellationToken) is { } missing)
        {
            return Fail(missing);
        }

        var now = time.GetUtcNow();
        if (AppRunRules.CheckQuota(await queries.CountsAsync(caller.AppId, now, cancellationToken), limits, now) is { } early)
        {
            return Fail(early);
        }

        var workspace = await workspaces.ResolveAsync(caller, subject.Value, limits, cancellationToken);
        if (workspace.IsFailure)
        {
            return Fail(workspace.Error!);
        }

        return await StartInWorkspaceAsync(caller, request, limits, pipelineKey, pinned, workspace.Value, cancellationToken);
    }

    private async Task<Result<AppRunStartResult>> StartInWorkspaceAsync(
        AppRunCaller caller, AppRunStartRequest request, AppRunLimits limits, string pipelineKey, PinnedPackVersion? pinned,
        AppWorkspace workspace, CancellationToken cancellationToken)
    {
        var version = pinned is null ? ProductVersion.Current : await VersionNumberAsync(pinned.VersionId, cancellationToken);
        Guid? replayOf = null;
        var start = new StartPipelineRun(workspace.ProjectId, pipelineKey, request.ApprovalMode, ProjectDefaultsMode, request.Inputs, UserId: null)
        {
            Pinned = pinned,
            BeforeSave = async (run, ct) =>
            {
                // §4.113: under the app's row lock concurrent starts of the app take turns, so each sees the key and the
                // runs of those that committed before it.
                var now = time.GetUtcNow();
                await db.Database.ExecuteSqlAsync($"SELECT id FROM developer_apps WHERE id = {caller.AppId} FOR UPDATE", ct);
                if (request.IdempotencyKey is { } key)
                {
                    var stored = await db.IdempotencyKeys.AsNoTracking().FirstOrDefaultAsync(k => k.AppId == caller.AppId && k.Key == key, ct);
                    switch (stored is null ? null : AppRunRules.Replay(stored.RequestHash, stored.CreatedAt, request.RequestHash, now))
                    {
                        case true:
                            // The same request committed while this one was checked: replay its run, start nothing.
                            replayOf = stored!.RunId;
                            return ReplayInstead;
                        case false:
                            return AppRunRules.IdempotencyConflict();
                        default:
                            if (stored is not null)
                            {
                                // Only an expired key is replaced: its new run is the one replayed from now on (§4.113, 25 hours later → r2).
                                await db.IdempotencyKeys.Where(k => k.AppId == caller.AppId && k.Key == key && k.CreatedAt == stored.CreatedAt).ExecuteDeleteAsync(ct);
                            }

                            break;
                    }
                }

                if (AppRunRules.CheckQuota(await queries.CountsAsync(caller.AppId, now, ct), limits, now) is { } quota)
                {
                    return quota;
                }

                // §4.113: count the start on the app's daily counter (a new UTC day starts again at 1), under the same lock.
                var day = AppRunRules.StartOfUtcDay(now);
                await db.DeveloperApps.Where(a => a.Id == caller.AppId).ExecuteUpdateAsync(
                    set => set
                        .SetProperty(a => a.RunStartsThatDay, a => a.RunStartsDay == day ? a.RunStartsThatDay + 1 : 1)
                        .SetProperty(a => a.RunStartsDay, day),
                    ct);

                if (request.IdempotencyKey is { } newKey)
                {
                    db.IdempotencyKeys.Add(new IdempotencyKey { AppId = caller.AppId, Key = newKey, RequestHash = request.RequestHash, RunId = run.Id, CreatedAt = now });
                }

                db.AddEvent(
                    EventTypes.AppRunStarted,
                    workspace.ProjectId,
                    new { runId = run.Id, pipelineId = AppRunRules.PublicPipelineId(caller.Slug, pinned is null, run.PipelineId), version, subject = workspace.Subject, appId = caller.AppId, clientId = caller.ClientId },
                    caller.Actor,
                    now);
                return null;
            },
        };

        Result<PipelineRun> started;
        try
        {
            started = await starter.StartAsync(start, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } && request.IdempotencyKey is { } key)
        {
            // Not expected (the lock orders starts), but a committed twin is still answered as it would be now.
            db.ChangeTracker.Clear();
            if (await ReplayAsync(caller, key, request.RequestHash, cancellationToken) is { } answer)
            {
                return answer;
            }

            throw;
        }

        if (started.IsFailure)
        {
            db.ChangeTracker.Clear();
            if (ReferenceEquals(started.Error, ReplayInstead) && replayOf is { } runId
                && await queries.FindAsync(caller.AppId, runId, cancellationToken) is { } earlier)
            {
                return Result.Success(new AppRunStartResult(earlier, Replayed: true));
            }

            return Fail(ReferenceEquals(started.Error, ReplayInstead) ? AppRunRules.IdempotencyConflict() : started.Error!);
        }

        var view = await queries.FindAsync(caller.AppId, started.Value.Id, cancellationToken)
            ?? throw new InvalidOperationException($"Run {started.Value.Id} wasn't found after its start.");
        return Result.Success(new AppRunStartResult(view, Replayed: false));
    }

    /// <summary>What the start's hook returns to roll the start back when the same request committed first; never shown.</summary>
    private static readonly DomainError ReplayInstead = new(EngineErrorCodes.IdempotencyConflict, "The same request started a run first.");

    /// <summary>The project mode a workspace run defaults to (a new project's, which app workspaces never change).</summary>
    private const ApprovalMode ProjectDefaultsMode = ProjectDefaults.Mode;

    /// <summary>§4.113: the stored key's run when it replays, a conflict, or <c>null</c> when there is no live key.</summary>
    private async Task<Result<AppRunStartResult>?> ReplayAsync(AppRunCaller caller, string key, string hash, CancellationToken cancellationToken)
    {
        var stored = await db.IdempotencyKeys.AsNoTracking().FirstOrDefaultAsync(k => k.AppId == caller.AppId && k.Key == key, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        switch (AppRunRules.Replay(stored.RequestHash, stored.CreatedAt, hash, time.GetUtcNow()))
        {
            case true:
                var view = await queries.FindAsync(caller.AppId, stored.RunId, cancellationToken);
                return view is null ? null : Result.Success(new AppRunStartResult(view, Replayed: true));
            case false:
                return Fail(AppRunRules.IdempotencyConflict());
            default:
                return null;
        }
    }

    /// <summary>The pipeline to run: an official pack's from the registry; a user pack's from the chosen published version
    /// (FR-481), which the run pins.</summary>
    private async Task<Result<(string Key, LoadedPipelineDefinition Loaded, PinnedPackVersion? Pinned)>> TargetAsync(
        AppRunCaller caller, AppRunStartRequest request, CancellationToken cancellationToken)
    {
        var kind = await db.Packs.AsNoTracking().Where(p => p.Id == caller.PackId).Select(p => (PackKind?)p.Kind).FirstOrDefaultAsync(cancellationToken);
        if (kind is null)
        {
            return NotFound<(string, LoadedPipelineDefinition, PinnedPackVersion?)>("The workflow was not found.");
        }

        if (string.IsNullOrWhiteSpace(request.Pipeline))
        {
            return Result.Failure<(string, LoadedPipelineDefinition, PinnedPackVersion?)>(
                new DomainError(ErrorCodes.Validation, "pipeline is required.") { Field = "pipeline" });
        }

        var official = kind == PackKind.Official;
        var pipelineKey = AppRunRules.PipelineKey(caller.Slug, official, request.Pipeline.Trim());
        if (official)
        {
            // FR-484: an official pack runs at the product version; any other version isn't available.
            if (!string.IsNullOrWhiteSpace(request.Version) && !string.Equals(request.Version.Trim(), ProductVersion.Current, StringComparison.Ordinal))
            {
                return Result.Failure<(string, LoadedPipelineDefinition, PinnedPackVersion?)>(
                    new DomainError(ErrorCodes.PackVersionUnavailable, $"Version '{request.Version.Trim()}' of this workflow isn't available."));
            }

            return pipelineKey is not null && registry.Registry is { } loadedRegistry && loadedRegistry.TryGet(pipelineKey, out var registered)
                && registered.Definition is not null && string.Equals(registered.PackId, caller.Slug, StringComparison.Ordinal)
                ? Result.Success<(string, LoadedPipelineDefinition, PinnedPackVersion?)>((pipelineKey, registered, null))
                : UnknownPipeline(request.Pipeline);
        }

        var resolved = await versions.ResolveAsync(caller.PackId, request.Version, cancellationToken);
        if (resolved.IsFailure)
        {
            return Result.Failure<(string, LoadedPipelineDefinition, PinnedPackVersion?)>(resolved.Error!);
        }

        var version = await userPacks.LoadVersionAsync(resolved.Value.Id, cancellationToken);
        if (version is null)
        {
            return Result.Failure<(string, LoadedPipelineDefinition, PinnedPackVersion?)>(
                new DomainError(ErrorCodes.PackVersionUnavailable, "This workflow version can't be read."));
        }

        return pipelineKey is not null && version.Pipelines.TryGetValue(pipelineKey, out var published) && published.Definition is not null
            ? Result.Success<(string, LoadedPipelineDefinition, PinnedPackVersion?)>((pipelineKey, published, new PinnedPackVersion(resolved.Value.Id, version)))
            : UnknownPipeline(request.Pipeline);
    }

    /// <summary>The inputs and approval mode, checked before a workspace exists (the engine checks them again).</summary>
    private DomainError? CheckInputs(LoadedPipelineDefinition loaded, AppRunStartRequest request)
    {
        var definition = loaded.Definition!;
        foreach (var (key, value) in request.Inputs ?? new Dictionary<string, System.Text.Json.JsonElement>())
        {
            if (definition.FindArtifact(key) is not { Input: true } artifact)
            {
                return new DomainError(ErrorCodes.Validation, $"'{key}' is not an input of this pipeline.") { Field = $"inputs.{key}" };
            }

            if (RunInputs.Content(artifact, value, loaded.PackId, schemas) is { IsFailure: true } content)
            {
                return content.Error;
            }
        }

        return RunInputs.ApprovalModeOf(definition, request.ApprovalMode, ProjectDefaultsMode) is null
            ? new DomainError(ErrorCodes.Validation, "This pipeline doesn't offer that approval mode.") { Field = "approvalMode" }
            : null;
    }

    /// <summary>FR-497, §4.115: the app's binding must be usable; its connection is read only for its owner and provider.</summary>
    private async Task<DomainError?> CheckLlmAsync(AppRunCaller caller, CancellationToken cancellationToken)
    {
        var app = await db.DeveloperApps.AsNoTracking()
            .Where(a => a.Id == caller.AppId)
            .Select(a => new { a.LlmProvider, a.LlmModel, a.LlmCredentialId })
            .FirstAsync(cancellationToken);
        var connection = app.LlmCredentialId is { } id
            ? await db.LlmCredentials.AsNoTracking().Where(c => c.Id == id).Select(c => new AppLlmConnection(c.Id, c.UserId, c.Provider)).FirstOrDefaultAsync(cancellationToken)
            : null;
        return AppLlmBindingRules.CheckUsable(new AppLlmBinding(app.LlmProvider, app.LlmModel, app.LlmCredentialId), connection, caller.OwnerUserId, providers.IsEnabled);
    }

    /// <summary>FR-524, §4.122: the secrets the pipeline can reach that the app must provide and hasn't (for every host the
    /// version sends them to). Reads only the hosts each value is confirmed for, never a value.</summary>
    private async Task<DomainError?> CheckSecretsAsync(AppRunCaller caller, LoadedPipelineDefinition loaded, UserPackVersion version, CancellationToken cancellationToken)
    {
        var rules = version.Rules.Rules.Values.ToList();
        var reachable = AppRunSecretRules.Reachable(loaded.Definition!, version.Tools, rules);
        if (reachable.Count == 0)
        {
            return null;
        }

        var confirmed = await db.AppPackSecrets.AsNoTracking()
            .Where(s => s.AppId == caller.AppId && s.PackId == caller.PackId)
            .Select(s => new { s.Name, s.ConfirmedHosts })
            .ToDictionaryAsync(s => s.Name, s => s.ConfirmedHosts, StringComparer.Ordinal, cancellationToken);
        var uses = AppRunSecretRules.Uses(reachable, PackListingDetail.Secrets(version.Tools.Values, rules, version.Secrets), confirmed);
        return AppRunSecretRules.Refusal(ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, uses));
    }

    private Task<string?> VersionNumberAsync(Guid versionId, CancellationToken cancellationToken) =>
        db.PackVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => v.Version).FirstOrDefaultAsync(cancellationToken);

    private static Result<(string, LoadedPipelineDefinition, PinnedPackVersion?)> UnknownPipeline(string pipeline) =>
        Result.Failure<(string, LoadedPipelineDefinition, PinnedPackVersion?)>(
            new DomainError(ErrorCodes.Validation, $"'{pipeline.Trim()}' is not a pipeline of this workflow.") { Field = "pipeline" });

    private static Result<T> NotFound<T>(string message) => Result.Failure<T>(new DomainError(ErrorCodes.NotFound, message));

    private static Result<AppRunStartResult> Fail(DomainError error) => Result.Failure<AppRunStartResult>(error);
}

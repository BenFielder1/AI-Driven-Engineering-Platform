using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Llm;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>FR-79, FR-157, FR-606–FR-608: <c>PATCH /api/projects/{id}/settings/llm</c>.</summary>
public static partial class ProjectSettingsEndpoints
{
    private static async Task<Results<Ok<LlmSettingsDto>, ValidationProblem, ProblemHttpResult>> UpdateLlmSettings(
        Guid id,
        UpdateLlmSettingsRequest request,
        IProjectAccess access,
        ICurrentUser currentUser,
        TevrinDbContext db,
        ILlmProviderCatalog catalog,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.ChangeSettings, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        // FR-79: the same project row lock as member role changes and removals, so a concurrent demotion either commits
        // first (and is seen below) or waits for this bind (and then clears it). Everything below is read under the lock.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await ProjectLocks.LockProjectAsync(db, id, cancellationToken);
        var callerId = grant.Value.UserId;
        var callerRole = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == id && m.UserId == callerId)
            .Select(m => (ProjectRole?)m.Role)
            .FirstOrDefaultAsync(cancellationToken);
        if (grant.Value.SystemRole != SystemRole.Admin && callerRole != ProjectRole.Owner)
        {
            // Demoted or removed while this request waited for the lock.
            return callerRole is null
                ? ApiProblems.NotFound("The project was not found.")
                : ApiProblems.Forbidden("Your project role doesn't allow this action.");
        }

        var settings = await LlmAsync(db, id, catalog, cancellationToken);
        var build = !await db.Projects.AsNoTracking().AnyAsync(p => p.Id == id && p.Kind != ProjectKind.Sdlc, cancellationToken);
        var oldProvider = settings.Provider;
        var provider = request.Provider ?? settings.Provider;
        var providerChanged = provider != settings.Provider;

        // FR-157: a provider this deployment disabled can't be chosen or kept (the Owner must choose another one).
        var enabled = LlmProviderRules.IsEnabled(provider, catalog.IsEnabled(provider));
        if (enabled.IsFailure)
        {
            return ApiProblems.FromError(enabled.Error!);
        }

        var current = settings.CredentialId is { } currentId ? await ConnectionAsync(db, currentId, cancellationToken) : null;
        var rows = await db.ProjectLlmConnections.Where(c => c.ProjectId == id).ToListAsync(cancellationToken);

        // FR-79: the default binding after the update. Sending a credentialId binds it (only the caller's own, for the
        // provider); null unbinds; omitting it keeps the binding unless the provider changes (a binding is for one provider),
        // when a connection the project already binds for the new provider (FR-607) takes its place.
        var defaultInput = request.CredentialIdSent
            ? new LlmConnectionInput { Provider = provider, CredentialId = request.CredentialId }
            : request.Connections?.LastOrDefault(c => c.Provider == provider);
        LlmConnectionRef? binding;
        if (defaultInput is not null)
        {
            var chosen = await BindableAsync(db, defaultInput, current, callerId, callerRole, provider, cancellationToken);
            if (chosen.IsFailure)
            {
                return BindProblem(chosen.Error!);
            }

            binding = chosen.Value;
        }
        else if (LlmConnectionRules.KeepsBinding(current?.Provider, provider))
        {
            binding = current;
        }
        else
        {
            binding = rows.FirstOrDefault(r => r.Provider == provider) is { } promoted
                ? new LlmConnectionRef(promoted.CredentialId, promoted.BoundByUserId, promoted.Provider)
                : null;
        }

        // FR-607: the other providers' bindings after the update (sent ones; the old default's moves here below).
        var others = rows.Where(r => r.Provider != provider)
            .ToDictionary(r => r.Provider, r => (LlmConnectionRef?)new LlmConnectionRef(r.CredentialId, r.BoundByUserId, r.Provider));
        foreach (var input in (request.Connections ?? []).Where(c => c.Provider != provider))
        {
            var kept = others.GetValueOrDefault(input.Provider);
            var chosen = await BindableAsync(db, input, kept, callerId, callerRole, input.Provider, cancellationToken);
            if (chosen.IsFailure)
            {
                return BindProblem(chosen.Error!);
            }

            others[input.Provider] = chosen.Value;
        }

        // A new provider starts from its default model unless the request sets one.
        var defaultModel = request.DefaultModel?.Trim() ?? (providerChanged ? catalog.DefaultModel(provider) : settings.DefaultModel);
        var legacy = request.ModelsByAgent is { } dto ? ProjectMapping.FromAgentModels(dto) : null;
        var validation = ProjectSettingsRules.ValidateLlm(
            provider,
            defaultModel,
            legacy?.ToDictionary(m => m.FieldName, m => m.Model),
            catalog.HasSystemKey(provider),
            hasBindingAfter: binding is not null,
            providerChanged);
        if (validation.IsFailure)
        {
            return ApiProblems.Validation(validation.Error!);
        }

        // FR-606, FR-607: the agents' own choices after the update. `agents` replaces them; the 1.1.x `modelsByAgent` sets
        // models on the default provider and clears only a choice on it; neither keeps them.
        var candidates = AgentCandidates(request, legacy, settings.ModelsByAgent, provider, build);
        var validated = LlmAgentSettingsRules.Validate(candidates, build, catalog.IsEnabled);
        if (validated.IsFailure)
        {
            return validated.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(validated.Error) : ApiProblems.FromError(validated.Error);
        }

        var choices = validated.Value;

        // The old default's connection stays bound while an agent still uses its provider.
        if (providerChanged && current is not null && current.Provider == oldProvider && !others.ContainsKey(oldProvider)
            && choices.Values.Any(c => c.Provider == oldProvider))
        {
            others[oldProvider] = current;
        }

        // An agent's provider without a binding is bound to the caller's newest valid connection for it, only when the
        // caller may bind it (a project Owner, FR-79): a system Admin who isn't an Owner never binds their own key, so the
        // agent's provider stays unconfigured (409 PROVIDER_NOT_CONFIGURED below).
        foreach (var needed in choices.Values.Select(c => c.Provider).Distinct()
            .Where(p => p != provider && others.GetValueOrDefault(p) is null && ProjectSettingsRules.RequiresApiKey(p) && !catalog.HasSystemKey(p))
            .ToList())
        {
            if (await NewestConnectionAsync(db, callerId, needed, cancellationToken) is { } newest
                && LlmConnectionRules.CanBind(callerId, callerRole, newest, needed).IsSuccess)
            {
                others[needed] = newest;
            }
        }

        // FR-607, FR-610: every agent's provider other than the default has a usable connection (unbinding the default one
        // stays allowed, FR-79: its runs then fail as not configured), and no newly chosen model is retired.
        bool HasConnection(LlmProvider p) => p == provider
            || (catalog.IsEnabled(p) && ProjectSettingsRules.IsConfigured(p, catalog.HasSystemKey(p), others.GetValueOrDefault(p) is not null));
        var changedAgents = choices.Where(c => !settings.ModelsByAgent.TryGetValue(c.Key, out var before) || before != c.Value).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var usable = LlmAgentSettingsRules.CheckUsable(choices, changedAgents, HasConnection, today);
        if (usable.IsFailure)
        {
            return ApiProblems.FromError(usable.Error!);
        }

        if (defaultModel != settings.DefaultModel
            && ModelCatalogRules.RetirementOf(ModelCatalog.Find(provider, defaultModel)?.RetiresOn, today) == ModelRetirement.Retired)
        {
            return ApiProblems.FromError(new DomainError(ErrorCodes.ModelUnavailable, $"{defaultModel} isn't available. Choose another default model.")
            {
                Details = [$"defaultModel: {defaultModel}"],
            });
        }

        var changes = Apply(db, settings, rows, provider, defaultModel, choices, binding, others);
        try
        {
            await SaveChangesAsync(db, id, "llm", changes, currentUser, time, loggers, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            // The connection was deleted between the check and the save (its deletion doesn't take the project lock).
            return ApiProblems.NotFound("The connection was not found.");
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await ProjectLlmView.ToDtoAsync(db, settings, catalog, LlmBindings.CanBind(callerRole), cancellationToken));
    }

    /// <summary>The sent agent choices: <c>agents</c> (replaces), else the 1.1.x <c>modelsByAgent</c> merged into the
    /// current ones (a <c>null</c> clears only a choice on the default provider), else the current ones.</summary>
    private static List<AgentChoiceCandidate> AgentCandidates(
        UpdateLlmSettingsRequest request,
        IReadOnlyList<(string Agent, string FieldName, string? Model)>? legacy,
        IReadOnlyDictionary<string, LlmChoice> current,
        LlmProvider provider,
        bool build)
    {
        List<AgentChoiceCandidate> candidates;
        if (request.Agents is { } agents)
        {
            candidates = [.. agents.Select(a => new AgentChoiceCandidate(a.Key, a.Value?.Provider, a.Value?.Model))];
        }
        else if (legacy is not null)
        {
            var merged = current.ToDictionary(c => c.Key, c => new AgentChoiceCandidate(c.Key, c.Value.Provider, c.Value.Model), StringComparer.Ordinal);
            foreach (var (agent, _, model) in legacy)
            {
                if (model is not null)
                {
                    merged[agent] = new AgentChoiceCandidate(agent, provider, model);
                }
                else if (merged.TryGetValue(agent, out var existing) && existing.Provider == provider)
                {
                    merged.Remove(agent);
                }
            }

            candidates = [.. merged.Values];
        }
        else
        {
            candidates = [.. current.Select(c => new AgentChoiceCandidate(c.Key, c.Value.Provider, c.Value.Model))];
        }

        // FR-608: an engine project has no Build agents; "use the default" entries (a whole 1.0.0 form) are nothing to save.
        return build ? candidates : [.. candidates.Where(c => c.Provider is not null || c.Model is not null)];
    }

    /// <summary>Writes the update and returns the changed field names (for the event and log).</summary>
    private static List<string> Apply(
        TevrinDbContext db,
        ProjectLlmSettings settings,
        List<ProjectLlmConnection> rows,
        LlmProvider provider,
        string defaultModel,
        IReadOnlyDictionary<string, LlmChoice> choices,
        LlmConnectionRef? binding,
        Dictionary<LlmProvider, LlmConnectionRef?> others)
    {
        var changes = new List<string>();
        if (provider != settings.Provider)
        {
            settings.Provider = provider;
            changes.Add("provider");
        }

        if (defaultModel != settings.DefaultModel)
        {
            settings.DefaultModel = defaultModel;
            changes.Add("defaultModel");
        }

        if (choices.Count != settings.ModelsByAgent.Count || choices.Any(c => !settings.ModelsByAgent.TryGetValue(c.Key, out var v) || v != c.Value))
        {
            settings.ModelsByAgent = new Dictionary<string, LlmChoice>(choices, StringComparer.Ordinal);
            changes.Add("modelsByAgent");
        }

        if (binding?.Id != settings.CredentialId)
        {
            // The binding Owner is the connection's owner (D-V2-5: runs use it on their behalf).
            settings.CredentialId = binding?.Id;
            settings.BoundByUserId = binding?.UserId;
            changes.Add("credentialId");
        }

        // FR-607: one row per provider other than the default.
        var connectionsChanged = false;
        foreach (var row in rows)
        {
            if (row.Provider == provider || others.GetValueOrDefault(row.Provider) is not { } wanted || wanted.Id != row.CredentialId)
            {
                db.ProjectLlmConnections.Remove(row);
                connectionsChanged = true;
            }
        }

        foreach (var (p, wanted) in others)
        {
            if (wanted is not null && p != provider && !rows.Any(r => r.Provider == p && r.CredentialId == wanted.Id))
            {
                db.ProjectLlmConnections.Add(new ProjectLlmConnection { ProjectId = settings.ProjectId, Provider = p, CredentialId = wanted.Id, BoundByUserId = wanted.UserId });
                connectionsChanged = true;
            }
        }

        if (connectionsChanged)
        {
            changes.Add("connections");
        }

        return changes;
    }

    /// <summary>FR-79: the binding an input asks for: <c>null</c> to unbind, the kept connection (no ownership check: it
    /// changes nothing), or the caller's own connection for <paramref name="provider"/>.</summary>
    private static async Task<Result<LlmConnectionRef?>> BindableAsync(
        TevrinDbContext db,
        LlmConnectionInput input,
        LlmConnectionRef? kept,
        Guid callerId,
        ProjectRole? callerRole,
        LlmProvider provider,
        CancellationToken cancellationToken)
    {
        if (input.CredentialId is not { } credentialId)
        {
            return Result.Success<LlmConnectionRef?>(null);
        }

        var connection = credentialId == kept?.Id ? kept : await ConnectionAsync(db, credentialId, cancellationToken);
        var allowed = connection == kept && connection is not null
            ? LlmConnectionRules.CanBind(connection.UserId, ProjectRole.Owner, connection, provider)
            : LlmConnectionRules.CanBind(callerId, callerRole, connection, provider);
        return allowed.IsFailure ? Result.Failure<LlmConnectionRef?>(allowed.Error!) : Result.Success(connection);
    }

    private static Results<Ok<LlmSettingsDto>, ValidationProblem, ProblemHttpResult> BindProblem(DomainError error) =>
        error.Code == ErrorCodes.Validation ? ApiProblems.Validation(error) : ApiProblems.FromError(error);

    private static Task<LlmConnectionRef?> ConnectionAsync(TevrinDbContext db, Guid credentialId, CancellationToken cancellationToken) =>
        db.LlmCredentials.AsNoTracking()
            .Where(c => c.Id == credentialId)
            .Select(c => new LlmConnectionRef(c.Id, c.UserId, c.Provider))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The caller's newest connection for <paramref name="provider"/> whose last check didn't fail (FR-159).</summary>
    private static Task<LlmConnectionRef?> NewestConnectionAsync(TevrinDbContext db, Guid userId, LlmProvider provider, CancellationToken cancellationToken) =>
        db.LlmCredentials.AsNoTracking()
            .Where(c => c.UserId == userId && c.Provider == provider && c.Status != LlmCredentialStatus.Invalid)
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Select(c => new LlmConnectionRef(c.Id, c.UserId, c.Provider))
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task<ProjectLlmSettings> LlmAsync(TevrinDbContext db, Guid id, ILlmProviderCatalog catalog, CancellationToken cancellationToken)
    {
        var settings = await db.ProjectLlmSettings.FirstOrDefaultAsync(s => s.ProjectId == id, cancellationToken);
        if (settings is null)
        {
            settings = DefaultLlm(id, catalog);
            db.ProjectLlmSettings.Add(settings);
        }

        return settings;
    }

    /// <summary>FR-606: the server default provider and model, and no agent with a model of its own.</summary>
    private static ProjectLlmSettings DefaultLlm(Guid id, ILlmProviderCatalog catalog)
    {
        var provider = catalog.FallbackProvider;
        return new ProjectLlmSettings
        {
            ProjectId = id,
            Provider = provider,
            DefaultModel = catalog.DefaultModel(provider),
            ModelsByAgent = new Dictionary<string, LlmChoice>(StringComparer.Ordinal),
        };
    }
}

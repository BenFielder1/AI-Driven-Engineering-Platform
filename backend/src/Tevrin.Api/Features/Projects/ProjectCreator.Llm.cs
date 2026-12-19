using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Llm;

namespace Tevrin.Api.Features.Projects;

public sealed partial class ProjectCreator
{
    /// <summary>The new project's LLM settings (FR-159, FR-606, FR-607): provider, default model, the agents' own choices,
    /// the bound connection of the default provider and of each other provider an agent uses, and whether it was the
    /// default.</summary>
    internal sealed record LlmPlan(
        LlmProvider Provider,
        string DefaultModel,
        IReadOnlyDictionary<string, LlmChoice> Agents,
        LlmConnectionRef? Binding,
        bool Defaulted)
    {
        /// <summary>FR-607: the connections for providers other than <see cref="Provider"/>.</summary>
        public IReadOnlyList<LlmConnectionRef> OtherBindings { get; init; } = [];
    }

    /// <summary>
    /// FR-157, FR-159, §4.24, FR-606, FR-607: the LLM settings of a project created by <paramref name="ownerId"/>.
    /// <list type="bullet">
    /// <item>No <paramref name="choice"/>: <see cref="ILlmProviderCatalog.DefaultForNewProject"/> for the creator's
    /// connections (<c>LLM_PROVIDER_UNAVAILABLE</c> when no enabled provider is usable); no agent has a model of its own.</item>
    /// <item>A choice: the provider must be enabled (<c>LLM_PROVIDER_UNAVAILABLE</c>), the models non-blank (<c>VALIDATION</c>),
    /// a sent connection the creator's own for that provider (<see cref="LlmConnectionRules.CanBind"/>: <c>NOT_FOUND</c>,
    /// <c>CREDENTIAL_NOT_OWNER</c>, <c>VALIDATION</c>), and the provider usable by the creator (<c>LLM_PROVIDER_UNAVAILABLE</c>).
    /// Agents' own choices (<c>agents</c>, or the 1.1.x <c>modelsByAgent</c> on the provider) need their providers enabled and
    /// usable: each other provider is bound to the creator's newest valid connection for it (<c>PROVIDER_NOT_CONFIGURED</c>
    /// without one and no allowed system key; <c>MODEL_UNAVAILABLE</c> for a retired model).</item>
    /// </list>
    /// A provider that needs a key and has no usable system key is bound to the sent connection, else to the creator's newest
    /// valid connection for it, so the first run has a key (FR-79 binding semantics). Connections whose last check failed
    /// (<c>invalid</c>) count for nothing here: not for availability, the default, or the fallback binding.
    /// </summary>
    internal async Task<Result<LlmPlan>> PlanLlmAsync(CreateProjectLlmRequest? choice, Guid ownerId, CancellationToken cancellationToken)
    {
        var connections = await db.LlmCredentials.AsNoTracking()
            .Where(c => c.UserId == ownerId)
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Where(c => c.Status != LlmCredentialStatus.Invalid) // FR-159: an invalid connection doesn't make a provider usable
            .Select(c => new { c.Id, c.UserId, c.Provider })
            .ToListAsync(cancellationToken);
        LlmConnectionRef? NewestConnection(LlmProvider provider) =>
            connections
                .Where(c => c.Provider == provider)
                .Select(c => new LlmConnectionRef(c.Id, c.UserId, c.Provider))
                .FirstOrDefault();
        bool NeedsBinding(LlmProvider provider) => ProjectSettingsRules.RequiresApiKey(provider) && !llm.HasSystemKey(provider);

        var none = new Dictionary<string, LlmChoice>(StringComparer.Ordinal);
        if (choice is null)
        {
            var defaulted = ProjectSettingsRules.DefaultedLlm(llm.DefaultForNewProject([.. connections.Select(c => c.Provider)]), llm.DefaultModel);
            if (defaulted.IsFailure)
            {
                return Result.Failure<LlmPlan>(defaulted.Error!);
            }

            var (provider, model) = defaulted.Value;
            return Result.Success(new LlmPlan(provider, model, none, NeedsBinding(provider) ? NewestConnection(provider) : null, Defaulted: true));
        }

        var enabled = LlmProviderRules.IsEnabled(choice.Provider, llm.IsEnabled(choice.Provider));
        if (enabled.IsFailure)
        {
            return Result.Failure<LlmPlan>(enabled.Error!);
        }

        var sentModels = choice.ModelsByAgent is { } dto ? ProjectMapping.FromAgentModels(dto) : null;
        var models = ProjectSettingsRules.ValidateLlm(
            choice.Provider,
            choice.DefaultModel,
            sentModels?.ToDictionary(m => m.FieldName, m => m.Model),
            hasSystemKey: true,
            hasBindingAfter: true,
            providerChanged: false,
            prefix: "llm.");
        if (models.IsFailure)
        {
            return Result.Failure<LlmPlan>(models.Error!);
        }

        LlmConnectionRef? binding = null;
        if (choice.CredentialId is { } credentialId)
        {
            var connection = await db.LlmCredentials.AsNoTracking()
                .Where(c => c.Id == credentialId)
                .Select(c => new LlmConnectionRef(c.Id, c.UserId, c.Provider))
                .FirstOrDefaultAsync(cancellationToken);
            var allowed = LlmConnectionRules.CanBind(ownerId, ProjectRole.Owner, connection, choice.Provider);
            if (allowed.IsFailure)
            {
                var error = allowed.Error!;
                return Result.Failure<LlmPlan>(error.Code == ErrorCodes.Validation
                    ? error with { Details = [.. error.Details.Select(d => "llm." + d)] }
                    : error with { Field = "llm.credentialId" });
            }

            binding = connection;
        }

        var usable = LlmProviderRules.CanChoose(choice.Provider, llm.Availability(choice.Provider, connections.Count(c => c.Provider == choice.Provider)));
        if (usable.IsFailure)
        {
            return Result.Failure<LlmPlan>(usable.Error!);
        }

        if (binding is null && NeedsBinding(choice.Provider))
        {
            binding = NewestConnection(choice.Provider);
        }

        // FR-607: the agents' own choices: `agents` wins over the 1.1.x `modelsByAgent` (models on the provider).
        var candidates = new Dictionary<string, AgentChoiceCandidate>(StringComparer.Ordinal);
        foreach (var (agent, _, model) in sentModels ?? [])
        {
            if (model is not null)
            {
                candidates[agent] = new AgentChoiceCandidate(agent, choice.Provider, model);
            }
        }

        foreach (var (agent, own) in choice.Agents ?? [])
        {
            candidates[agent] = new AgentChoiceCandidate(agent, own?.Provider, own?.Model);
        }

        var validated = LlmAgentSettingsRules.Validate([.. candidates.Values], buildProject: true, llm.IsEnabled, prefix: "llm.");
        if (validated.IsFailure)
        {
            return Result.Failure<LlmPlan>(validated.Error!);
        }

        var agents = validated.Value;
        var others = agents.Values.Select(c => c.Provider).Distinct()
            .Where(p => p != choice.Provider && NeedsBinding(p))
            .Select(NewestConnection)
            .OfType<LlmConnectionRef>()
            .ToList();
        bool HasConnection(LlmProvider p) => p == choice.Provider
            || (llm.IsEnabled(p) && ProjectSettingsRules.IsConfigured(p, llm.HasSystemKey(p), others.Any(o => o.Provider == p)));
        var checkedChoices = LlmAgentSettingsRules.CheckUsable(
            agents, agents.Keys.ToHashSet(StringComparer.Ordinal), HasConnection, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        if (checkedChoices.IsFailure)
        {
            return Result.Failure<LlmPlan>(checkedChoices.Error!);
        }

        return Result.Success(new LlmPlan(choice.Provider, choice.DefaultModel.Trim(), agents, binding, Defaulted: false) { OtherBindings = others });
    }

    /// <summary>FR-607: the new project's connections for the other providers its agents use (the binding Owner is the
    /// creator, the connections' owner).</summary>
    private void AddConnections(Guid projectId, LlmPlan plan)
    {
        foreach (var other in plan.OtherBindings)
        {
            db.ProjectLlmConnections.Add(new ProjectLlmConnection { ProjectId = projectId, Provider = other.Provider, CredentialId = other.Id, BoundByUserId = other.UserId });
        }
    }
}

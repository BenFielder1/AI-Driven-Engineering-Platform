using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-159: the LLM choice of a new project. <c>provider</c> must be enabled and usable by the caller (else 400
/// <c>LLM_PROVIDER_UNAVAILABLE</c>). <c>credentialId</c> binds one of the caller's own connections for that provider, as
/// <c>PATCH …/settings/llm</c> does (FR-79: 403 <c>CREDENTIAL_NOT_OWNER</c> for another user's, 404 <c>NOT_FOUND</c> for an
/// unknown one, 400 <c>VALIDATION</c> for one of another provider); omitted, a provider that needs a key and has no usable
/// system key is bound to the caller's newest connection for it. <c>defaultModel</c> is required (400 <c>VALIDATION</c>
/// when blank) and need not be in the catalog. FR-606, FR-607 (1.1.0, the wizard's advanced section): <c>agents</c> gives
/// agents a provider and model of their own; every other agent uses the project default (there are no configured per-agent
/// defaults). An agent's provider other than <c>provider</c> is bound to the caller's newest valid connection for it (409
/// <c>PROVIDER_NOT_CONFIGURED</c> naming the agents when there is none and no allowed system key; 409
/// <c>MODEL_UNAVAILABLE</c> for a retired model). <c>modelsByAgent</c> (1.1.x compatibility) gives models on
/// <c>provider</c>; <c>agents</c> wins for an agent in both.
/// </summary>
public sealed record CreateProjectLlmRequest
{
    public required LlmProvider Provider { get; init; }

    public Guid? CredentialId { get; init; }

    [Required]
    [MaxLength(ProjectLimits.ModelMaxLength)]
    public required string DefaultModel { get; init; }

    /// <summary>Deprecated in 1.1.0, still accepted in 1.1.x: models on <see cref="Provider"/>. Use <see cref="Agents"/>.</summary>
    public AgentModelsDto? ModelsByAgent { get; init; }

    /// <summary>FR-607: an agent's own provider and model, by agent key (<c>idea_refinement</c>, <c>spec_generator</c>,
    /// <c>plan_generator</c>, <c>code_generator</c>, <c>code_review</c>, <c>stack_analyst</c>, <c>stack_advisor</c>); <c>null</c> or omitted uses the
    /// project default. <c>build_fix</c> follows <c>code_review</c>.</summary>
    public Dictionary<string, AgentLlmChoiceDto?>? Agents { get; init; }
}

/// <summary>
/// Model id per agent, on the project's provider (1.1.x compatibility: <c>agents</c> replaces it). An omitted or
/// <c>null</c> agent uses the default model; in responses, an agent whose own choice is on another provider shows
/// <c>null</c> here (see <c>agents</c>).
/// </summary>
public sealed record AgentModelsDto
{
    [MaxLength(ProjectLimits.ModelMaxLength)]
    public string? IdeaRefinement { get; init; }

    [MaxLength(ProjectLimits.ModelMaxLength)]
    public string? SpecGenerator { get; init; }

    [MaxLength(ProjectLimits.ModelMaxLength)]
    public string? PlanGenerator { get; init; }

    [MaxLength(ProjectLimits.ModelMaxLength)]
    public string? CodeGenerator { get; init; }

    [MaxLength(ProjectLimits.ModelMaxLength)]
    public string? CodeReview { get; init; }

    /// <summary>FR-180: the Stack Analyst's model (D-V5-7: its own setting).</summary>
    [MaxLength(ProjectLimits.ModelMaxLength)]
    public string? StackAnalyst { get; init; }
}

/// <summary>FR-607 (1.1.0): an agent's own provider and model (§4.132 rule 1).</summary>
public sealed record AgentLlmChoiceDto
{
    public required LlmProvider Provider { get; init; }

    [Required]
    [MaxLength(ProjectLimits.ModelMaxLength)]
    public required string Model { get; init; }
}

/// <summary>Whether a provider can be used: an allowed system key is configured or the project has a bound connection for it (Ollama and Fake are always configured).</summary>
public sealed record LlmProviderStatusDto(LlmProvider Provider, bool Configured, string DefaultModel);

/// <summary>The Owner who bound a project's LLM connection (FR-79).</summary>
public sealed record LlmBindingUserDto(Guid Id, string Name);

/// <summary>
/// The connection bound to a project (FR-79), shown to every member as e.g. "Anthropic · connected by Ana (••••a1b2)".
/// Never contains the key. <c>credentialId</c> only lets the binding Owner recognise their own connection; nobody else can
/// bind it (<c>CREDENTIAL_NOT_OWNER</c>).
/// </summary>
public sealed record LlmBindingDto(
    Guid CredentialId,
    LlmProvider Provider,
    string Label,
    string Last4,
    LlmCredentialStatus Status,
    LlmBindingUserDto BoundBy);

/// <summary>
/// FR-607, FR-608 (1.1.0): a provider the project uses (its default, or an agent's own choice: a Build agent's in the
/// settings, or an engine project's own pack agent's) and the one connection the project binds for it (<c>null</c>: none).
/// <c>configured</c> is whether its agents can run: a bound connection, an allowed system key, or no key needed, and the
/// provider is enabled. <c>usedBy</c> lists the agent keys on it (empty for the default provider's other agents).
/// </summary>
public sealed record LlmProjectConnectionDto(
    LlmProvider Provider,
    bool IsDefault,
    bool Configured,
    LlmBindingDto? Binding,
    IReadOnlyList<string> UsedBy);

/// <summary>
/// LLM settings (FR-9, FR-22, FR-79). Keys are never returned. <c>hasApiKey</c> is true while a connection is bound for the
/// default provider (kept from 0.1.0); <c>binding</c> describes it (<c>null</c> when nothing is bound). <c>canBind</c> is
/// true when the caller is a project Owner and so may bind one of their own connections or unbind. <c>providers</c> lists
/// every provider with whether it's usable and its system default model; only providers enabled on this deployment are
/// listed (FR-157). FR-606–FR-608 (1.1.0): <c>agents</c> holds the agents with a provider and model of their own (every
/// other agent uses the default); <c>agentKeys</c> the agents that may have one (a Build project's six; none for an engine
/// or app project, whose agents choose in the pack, FR-608); <c>connections</c> the providers in use with their bound
/// connection. <c>modelsByAgent</c> is kept for 1.1.x: the choices on the default provider.
/// </summary>
public sealed record LlmSettingsDto(
    LlmProvider Provider,
    string DefaultModel,
    AgentModelsDto ModelsByAgent,
    bool HasApiKey,
    IReadOnlyList<LlmProviderStatusDto> Providers,
    LlmBindingDto? Binding,
    bool CanBind,
    IReadOnlyDictionary<string, AgentLlmChoiceDto> Agents,
    IReadOnlyList<string> AgentKeys,
    IReadOnlyList<LlmProjectConnectionDto> Connections);

/// <summary>FR-607 (1.1.0): binds one of the caller's own connections for <c>provider</c> (<c>credentialId</c>), or unbinds
/// it (<c>null</c>).</summary>
public sealed record LlmConnectionInput
{
    public required LlmProvider Provider { get; init; }

    public Guid? CredentialId { get; init; }
}

/// <summary>
/// Partial update of the LLM settings (Owner). Omitted fields are unchanged. FR-79: <c>credentialId</c> binds one of the
/// caller's own connections for the (new) default provider; <c>null</c> unbinds. Changing the provider without sending
/// <c>credentialId</c> drops a binding of the old provider unless an agent still uses that provider (it then stays bound for
/// them), and takes over a connection already bound for the new one. 0.1.0's per-project <c>apiKey</c>/<c>clearApiKey</c>
/// are gone: keys are added under Account → Connections (FR-78).
/// FR-606–FR-608 (1.1.0): <c>agents</c>, when sent, replaces the agents' own choices (an agent absent or <c>null</c> uses
/// the project default; Build projects only, else 400 <c>VALIDATION</c>). <c>connections</c> binds or unbinds a connection
/// per provider. An agent's provider without a binding is bound to the caller's newest valid connection for it. Errors:
/// 400 <c>VALIDATION</c> (an unknown agent, a blank model), 400 <c>LLM_PROVIDER_UNAVAILABLE</c> (a disabled provider), 409
/// <c>PROVIDER_NOT_CONFIGURED</c> (an agent's provider has no usable connection; <c>agents</c> names them), 409
/// <c>MODEL_UNAVAILABLE</c> (a newly chosen model is past its retirement date). <c>modelsByAgent</c> (1.1.x compatibility)
/// sets models on the default provider; a <c>null</c> field clears only a choice on the default provider.
/// </summary>
public sealed record UpdateLlmSettingsRequest
{
    private readonly Guid? _credentialId;

    public LlmProvider? Provider { get; init; }

    [StringLength(ProjectLimits.ModelMaxLength, MinimumLength = 1)]
    public string? DefaultModel { get; init; }

    /// <summary>Deprecated in 1.1.0, still accepted in 1.1.x. Use <see cref="Agents"/>.</summary>
    public AgentModelsDto? ModelsByAgent { get; init; }

    /// <summary>FR-607: the agents' own choices by agent key; replaces them all when sent.</summary>
    public Dictionary<string, AgentLlmChoiceDto?>? Agents { get; init; }

    /// <summary>FR-607: connections to bind (or, with <c>credentialId: null</c>, unbind) per provider.</summary>
    [MaxLength(16)]
    public List<LlmConnectionInput>? Connections { get; init; }

    /// <summary>The caller's connection to bind, or <c>null</c> to unbind. Omit it to keep the binding.</summary>
    public Guid? CredentialId
    {
        get => _credentialId;
        init
        {
            _credentialId = value;
            CredentialIdSent = true;
        }
    }

    /// <summary>Whether <c>credentialId</c> was in the request (JSON setters run only for sent properties).</summary>
    [JsonIgnore]
    public bool CredentialIdSent { get; private init; }
}

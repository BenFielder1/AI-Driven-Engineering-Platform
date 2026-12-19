using System.ComponentModel.DataAnnotations;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Api.Features.Connections;

/// <summary>A project that has an LLM connection bound (FR-79).</summary>
public sealed record LlmBoundProjectDto(Guid Id, string Name);

/// <summary>
/// One of the caller's LLM connections (FR-78). The key is never returned: only the provider, label, its last 4
/// characters, the validation status (<c>valid</c>, <c>invalid</c>, <c>unchecked</c>) and when it was last checked, plus
/// the projects it is bound to. <c>last4</c> is <c>????</c> for a key migrated from 0.1.0 until the start-up backfill reads it.
/// </summary>
public sealed record LlmCredentialDto(
    Guid Id,
    LlmProvider Provider,
    string Label,
    string Last4,
    LlmCredentialStatus Status,
    DateTimeOffset? LastValidatedAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<LlmBoundProjectDto> BoundProjects);

/// <summary>
/// The caller's LLM connections, newest first (FR-78), and <c>keylessProviders</c>: the providers that need no key and
/// are always available (Ollama at the system base URL, and Fake), when enabled on this deployment (FR-157).
/// </summary>
public sealed record LlmConnectionsDto(IReadOnlyList<LlmCredentialDto> Credentials, IReadOnlyList<LlmProvider> KeylessProviders);

/// <summary>Add an LLM connection (FR-78, FR-598): a hosted provider (<c>anthropic</c>, <c>openai</c>, <c>gemini</c>,
/// <c>xai</c>, <c>mistral</c> or <c>openrouter</c>), a label and the key. The key is checked with
/// the provider before anything is saved.</summary>
public sealed record CreateLlmCredentialRequest
{
    public required LlmProvider Provider { get; init; }

    [Required]
    [MaxLength(LlmConnectionRules.MaxLabelLength)]
    public required string Label { get; init; }

    [Required]
    [MaxLength(LlmConnectionRules.MaxApiKeyLength)]
    public required string ApiKey { get; init; }
}

/// <summary>Rename an LLM connection (FR-78).</summary>
public sealed record UpdateLlmCredentialRequest
{
    [Required]
    [MaxLength(LlmConnectionRules.MaxLabelLength)]
    public required string Label { get; init; }
}

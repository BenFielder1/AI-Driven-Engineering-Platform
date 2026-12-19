using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-610 (1.1.0): the host's check before a run starts. A start is refused with <c>PROVIDER_NOT_CONFIGURED</c> naming the
/// agents and providers with no usable connection (§4.132 rules 1 and 2), or <c>MODEL_UNAVAILABLE</c> naming a model past its
/// retirement date. Installed packs and app runs fall back as §4.132 rule 3 says, so only a retired model refuses them.
/// </summary>
public interface ILlmStartCheck
{
    /// <summary>The refusal of starting <paramref name="definition"/> in <paramref name="projectId"/>, or <c>null</c>.</summary>
    Task<DomainError?> CheckAsync(Guid projectId, PipelineDefinition definition, CancellationToken cancellationToken);
}

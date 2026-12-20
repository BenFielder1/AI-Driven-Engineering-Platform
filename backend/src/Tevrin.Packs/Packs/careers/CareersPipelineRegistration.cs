using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>
/// FR-378–FR-390: the job applications pack in the host. <see cref="OfficialPacks"/> registers its folder (its two
/// definitions, schemas, agents and rules); this class (FR-579) adds only the fact-checker's <c>{{STAGE_ID}}</c>
/// (<see cref="CareersStageContextProvider"/>, FR-385, D-0.9.0-13). 1.1.0 (FR-621): every guard and handler of the pack is
/// a rule the engine runs with the inputs the rule declares, so the pack binds none and has no inputs sources. Nothing is
/// external: the pack has no tools and no external handlers (FR-388).
/// </summary>
public sealed class CareersPipelineRegistration : IPackServices
{
    public string PackId => CareersPack.PackId;

    public void AddServices(IServiceCollection services)
    {
        services.AddScoped<IAgentContextProvider>(_ => new CareersStageContextProvider(CareersPack.ApplicationPipelineId));
        services.AddScoped<IAgentContextProvider>(_ => new CareersStageContextProvider(CareersPack.DigestPipelineId));
    }
}

/// <summary>
/// FR-385, D-0.9.0-13: the <c>stage_id</c> context of a careers pipeline's agents: the id of the stage the agent runs on
/// (for the shared fact-checker prompt, <c>tailor</c> or <c>letter</c>). The engine doesn't put the stage id in a prompt
/// itself; the pack registers the context name (<see cref="CareersPrompts.StageIdContext"/>).
/// </summary>
public sealed class CareersStageContextProvider(string pipelineId) : IAgentContextProvider
{
    public string PipelineId => pipelineId;

    public Task<IReadOnlyList<AgentContextSection>> GetContextAsync(AgentContextRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult<IReadOnlyList<AgentContextSection>>([new AgentContextSection(CareersPrompts.StageIdContext, request.StageId)]);
    }
}

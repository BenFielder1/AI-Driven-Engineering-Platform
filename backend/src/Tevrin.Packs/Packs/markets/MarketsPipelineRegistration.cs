using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Markets;

/// <summary>
/// FR-418–FR-429: the market research desk pack in the host. <see cref="OfficialPacks"/> registers its folder (its definition, schemas and prompts); this class (FR-579)
/// binds its compiled guards and handlers by name (FR-518, 1.0.0: the universe veto and the record are rules of the pack,
/// <see cref="MarketsRules"/>), implements what they read besides the engine's facts
/// (<see cref="MarketsInputsSource"/>), fills the rebuttals' <c>{{SIDE}}</c> and the post-mortem's <c>{{GRADES}}</c>
/// (<see cref="MarketsContextProvider"/>, D-0.9.0-13). The price history, FR-419's read-only Alpaca adapter as the pack's
/// <see cref="IPriceHistorySource"/>, lives in Tevrin.Infrastructure and the host binds it. Nothing is external: the pack has no tools and no external handlers, and
/// nothing is traded (FR-425).
/// </summary>
public sealed class MarketsPipelineRegistration : IPackServices
{
    public string PackId => MarketsPack.PackId;

    public void AddServices(IServiceCollection services)
    {
        services.AddScoped<IMarketsInputsSource, MarketsInputsSource>();
        services.AddScoped<IAgentContextProvider, MarketsContextProvider>();

        services.AddPipelineGuard<CaseGroundingGuard>(MarketsGuardNames.CaseGrounding);
        services.AddPipelineGuard<RiskLimitsGuard>(MarketsGuardNames.RiskLimits);

        services.AddPipelineStageHandler<PriceSnapshotHandler>(MarketsHandlerNames.PriceSnapshot);
        services.AddPipelineStageHandler<GradeHandler>(MarketsHandlerNames.Grade);
    }
}

/// <summary>
/// FR-418, FR-352: the markets guards' and handlers' reads. <c>desk_profile</c> and <c>portfolio</c> are the versions the
/// run pinned at its start; any other key is the run's newest current plain version (no variant, follow-up output or map
/// item; not superseded, invalidated, rejected or corrupted, a failed integrity check counting as corrupted, FR-20).
/// </summary>
public sealed class MarketsInputsSource(IEngineDbContext db) : PackInputsSource(db), IMarketsInputsSource
{
    public async Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactKey);
        var run = await FindRunAsync(runId, cancellationToken);
        return run is null ? null : await PinnedOrCurrentAsync(run, artifactKey, cancellationToken);
    }

    public Task<DateTimeOffset?> ReadRunStartAsync(Guid runId, CancellationToken cancellationToken) =>
        Db.PipelineRuns.AsNoTracking().Where(r => r.Id == runId).Select(r => (DateTimeOffset?)r.StartedAt).FirstOrDefaultAsync(cancellationToken);
}

/// <summary>
/// FR-421, FR-427, D-0.9.0-13: the context the engine doesn't put in a prompt itself. A rebuttal agent gets its side as
/// <c>side</c> (<c>bull</c> or <c>bear</c>, from its agent key: the two share one prompt). The post-mortem gets the newest
/// <c>grade</c> check's output as <c>grades</c> (a follow-up's labelled output is never a stage input), or a line saying
/// there is none. Other agents get nothing.
/// </summary>
public sealed class MarketsContextProvider(IEngineDbContext db) : IAgentContextProvider
{
    public const string NoGrades = "No grade check has stored a result for this run.";

    public string PipelineId => MarketsPack.PipelineId;

    public async Task<IReadOnlyList<AgentContextSection>> GetContextAsync(AgentContextRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        switch (request.AgentKey)
        {
            case MarketsAgents.BullRebuttal:
                return [new AgentContextSection(MarketsPrompts.SideContext, "bull")];
            case MarketsAgents.BearRebuttal:
                return [new AgentContextSection(MarketsPrompts.SideContext, "bear")];
            case MarketsAgents.PostMortem:
                var grades = await db.Artifacts.AsNoTracking()
                    .Where(a => a.PipelineRunId == request.RunId && a.Type == MarketsArtifacts.Grade && a.Variant != null
                        && a.Status != ArtifactStatus.Corrupted && a.Status != ArtifactStatus.Invalidated)
                    .ToListAsync(cancellationToken);
                var newest = GradeRules.NewestCheck(grades.Where(PackInputsSource.Intact).Select(a => new GradeCheckOutput(a.Variant, a.CreatedAt, a.Content)));
                return [new AgentContextSection(MarketsPrompts.GradesContext, newest ?? NoGrades)];
            default:
                return [];
        }
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Tevrin.Api.Agents;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Specs;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure;

namespace Tevrin.UnitTests.Agents;

/// <summary>
/// FR-318: the SDLC's engine wiring as the host registers it (<see cref="SdlcAgentExtensionRegistration"/>, the SDLC
/// pipeline, the infrastructure's LLM catalog), with the database seams in memory and a scripted Fake provider. A spec job
/// is <see cref="SpecGenerationJobHandler"/>'s request for a first version without a stack.
/// </summary>
internal sealed class SdlcAgentStageHarness : IDisposable
{
    public const string ProjectRequest = "# Demo: Todo API\n\n## Summary\nA todo list API.";

    private readonly ServiceProvider _provider;

    public SdlcAgentStageHarness(params string?[] replies)
        : this(SdlcAgents.SpecGenerator, [], replies)
    {
    }

    public SdlcAgentStageHarness(string agent, IEnumerable<IFakeToolScript> scripts, params string?[] replies)
        : this(agent, scripts, new Tevrin.Infrastructure.Agents.FakeCodeConversation(), replies)
    {
    }

    public SdlcAgentStageHarness(string agent, IEnumerable<IFakeToolScript> scripts, IFakeToolConversation conversation, params string?[] replies)
    {
        Provider = new SequenceProvider(new FakeLlmProvider([new AgentReplies(agent, replies)], scripts, [], [conversation]));
        Data = new MemoryRunData(Store);
        Context = new NoIterationSource(Data);
        var settings = new Dictionary<string, string?>
        {
            ["Llm:DefaultProvider"] = "fake",
            ["Llm:Providers:Anthropic:DefaultModel"] = "claude-opus-5-5",
            ["Llm:Providers:OpenAI:DefaultModel"] = "gpt-6-astra",
            ["Llm:Providers:Ollama:DefaultModel"] = "qwen2.5-coder",
            ["Llm:Providers:Fake:DefaultModel"] = "fake-1",
        };
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddTevrinInfrastructure(configuration);
        services.AddSdlcPipeline();
        services.AddSdlcAgentExtensions();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IAgentStageStore>(Store);
        services.AddSingleton<ISdlcAgentRunData>(Data);
        services.AddSingleton<ILlmResolver>(new FixedResolver(Provider));
        services.AddSingleton<ILlmOutputLimits, FixedOutputLimits>();
        services.AddSingleton<IRepoToolOpener>(Repo);
        services.AddSingleton<ISdlcContextSource>(Context);
        services.AddScoped<IEngineDbContext, OfflineEngineDbContext>();
        _provider = services.BuildServiceProvider();

        var registry = _provider.GetRequiredService<PipelineRegistry>();
        Assert.True(registry.TryGet(SdlcPack.PipelineId, out var loaded));
        Data.Project.CurrentReleaseVersionId = Guid.CreateVersion7();
        Run = new PipelineRun
        {
            ProjectId = Data.Project.Id,
            PipelineId = SdlcPack.PipelineId,
            DefinitionHash = loaded.Hash!,
            SubjectId = Data.Project.CurrentReleaseVersionId,
            CurrentStage = "specification",
            PackStatus = "active",
        };
        Store.Runs.Add(Run);
    }

    public MemoryAgentStageStore Store { get; } = new();

    public MemoryRunData Data { get; }

    public NoIterationSource Context { get; }

    public TestRepoOpener Repo { get; } = new();

    public SequenceProvider Provider { get; }

    public PipelineRun Run { get; private set; }

    /// <summary>
    /// Pins <see cref="Run"/> (same id) to <paramref name="definition"/>, stored under <paramref name="hash"/> as a stored
    /// definition with every name registered (e.g. <see cref="SdlcOutputGuardFixture.Version2"/>).
    /// </summary>
    public void PinTo(string hash, Tevrin.Engine.Domain.Pipelines.PipelineDefinition definition)
    {
        Assert.True(_provider.GetRequiredService<PipelineRegistry>().TryGet(SdlcPack.PipelineId, out var loaded));
        _provider.GetRequiredService<PipelineDefinitionCache>().Add(hash, new StoredPipelineDefinition(loaded.PackId, definition));
        var run = Run;
        Store.Runs.Remove(run);
        Run = new PipelineRun
        {
            Id = run.Id,
            ProjectId = run.ProjectId,
            PipelineId = run.PipelineId,
            DefinitionHash = hash,
            SubjectId = run.SubjectId,
            CurrentStage = run.CurrentStage,
            PackStatus = run.PackStatus,
        };
        Store.Runs.Add(Run);
    }

    public IServiceProvider Services => _provider;

    /// <summary>The spec job's request and spec, as <see cref="SpecGenerationJobHandler"/> builds them.</summary>
    public static SdlcAgentStageCall SpecCall(JobExecution job, Guid projectId, string? previousSpec = null, string? feedback = null, bool missingInput = false)
    {
        var context = IterationContext.None.SpecContext;
        AgentRunRequest Request(string? previous, string? userFeedback) => new()
        {
            ProjectId = projectId,
            Agent = SdlcAgents.SpecGenerator,
            Job = job,
            Inputs = new Dictionary<string, string?>
            {
                ["PROJECT_REQUEST"] = missingInput ? null : ProjectRequest,
                ["SOURCE_ITEMS"] = null,
                ["SPEC_MODE"] = context.Mode,
                ["BASELINE_SPECIFICATION"] = null,
                ["CODEBASE_SUMMARY"] = null,
                ["PREVIOUS_SPECIFICATION"] = previous,
                ["STACK_GUIDANCE"] = null,
            },
            UserFeedback = userFeedback,
            Repo = RepoScope.BaseCommit,
        };

        var spec = new ArtifactAgentSpec(
            SdlcArtifacts.TechnicalSpecification,
            text => SpecValidator.Check(AgentOutput.UnwrapFence(text), context),
            (rejected, error) => Request(AgentOutput.UnwrapFence(rejected), ArtifactAgentSpec.JoinFeedback(feedback, SpecValidator.CorrectiveFeedback(error, context))));
        return new SdlcAgentStageCall(Request(previousSpec, feedback), spec);
    }

    /// <summary>Runs the spec stage for <paramref name="job"/> in a new scope, as the job does.</summary>
    public Task<AgentStageResult> RunAsync(JobExecution job, string? previousSpec = null, string? feedback = null, bool missingInput = false) =>
        RunCallAsync(SpecCall(job, Data.Project.Id, previousSpec, feedback, missingInput), "specification");

    /// <summary>Runs <paramref name="call"/> on <paramref name="stageId"/> in a new scope, as the job does.</summary>
    public async Task<AgentStageResult> RunCallAsync(SdlcAgentStageCall call, string stageId, Action<IServiceProvider>? prepare = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        await using var scope = _provider.CreateAsyncScope();
        prepare?.Invoke(scope.ServiceProvider);
        var result = await scope.ServiceProvider.GetRequiredService<AgentStageCoordinator>()
            .RunAsync(call.ToStageRequest(Run.Id, stageId, JobTriggers.StageEntered), TestContext.Current.CancellationToken);
        result.ThrowIfFailed();
        return result;
    }

    /// <summary>Runs the job layer (<see cref="SdlcAgentStageJob"/>) with <paramref name="target"/>.</summary>
    public async Task<Guid> RunJobAsync(SdlcAgentStageCall call, SdlcStageTarget target)
    {
        ArgumentNullException.ThrowIfNull(call);
        await using var scope = _provider.CreateAsyncScope();
        var job = new SdlcAgentStageJob(
            scope.ServiceProvider.GetRequiredService<AgentStageCoordinator>(),
            scope.ServiceProvider.GetRequiredService<SdlcAgentExtension>(),
            new FixedLocator(target),
            NullLogger<SdlcAgentStageJob>.Instance);
        return await job.RunAsync(call.Request, call.Spec, JobTriggers.StageEntered, TestContext.Current.CancellationToken);
    }

    /// <summary>Runs the job layer's reply-only path (<see cref="SdlcAgentStageJob.RunReplyAsync"/>) on the found stage.</summary>
    public async Task<AgentRunOutcome> RunReplyJobAsync(SdlcAgentStageCall call, string stageId)
    {
        ArgumentNullException.ThrowIfNull(call);
        await using var scope = _provider.CreateAsyncScope();
        var job = new SdlcAgentStageJob(
            scope.ServiceProvider.GetRequiredService<AgentStageCoordinator>(),
            scope.ServiceProvider.GetRequiredService<SdlcAgentExtension>(),
            new FixedLocator(new SdlcStageTarget.Found(Run.Id, stageId)),
            NullLogger<SdlcAgentStageJob>.Instance);
        return await job.RunReplyAsync(call.Request, call.Spec, JobTriggers.StageEntered, TestContext.Current.CancellationToken);
    }

    public static JobExecution Job(int attempt = 1, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), SdlcJobTypes.SpecGeneration, "{}", null, attempt);

    public void Dispose() => _provider.Dispose();
}

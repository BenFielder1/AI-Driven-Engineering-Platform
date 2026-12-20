using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-509: the data a declared input reads, as a seam over the engine's stores so <see cref="InputResolver"/> is tested
/// without a database. <see cref="Stages"/> serves the <c>from_runs</c> and <c>aggregate</c> lists through the same
/// <see cref="RunsInputs"/> and <see cref="AggregateInputs"/> code that agents and handlers already use.
/// </summary>
public interface IDeclaredInputsStore
{
    IAgentStageStore Stages { get; }

    /// <summary>The run's current version of <paramref name="key"/> (<see cref="RunArtifactReads.CurrentAsync"/>).</summary>
    Task<Artifact?> CurrentAsync(PipelineRun run, string key, CancellationToken cancellationToken);

    /// <summary>The version of project-scope <paramref name="key"/> the run pinned (<see cref="RunArtifactReads.PinnedAsync"/>).</summary>
    Task<Artifact?> PinnedAsync(PipelineRun run, string key, CancellationToken cancellationToken);

    /// <summary>Every locked or superseded version, oldest first (<see cref="RunArtifactReads.AllVersionsAsync"/>).</summary>
    Task<IReadOnlyList<Artifact>> AllVersionsAsync(PipelineRun run, string key, bool projectScope, CancellationToken cancellationToken);

    /// <summary>The validator findings stored on agent run <paramref name="agentRunId"/> of the run, or <c>null</c>.</summary>
    Task<string?> StoredFindingsAsync(PipelineRun run, Guid agentRunId, CancellationToken cancellationToken);

    /// <summary>The run's current declared scores (FR-395).</summary>
    Task<IReadOnlyList<CurrentOutcome>> CurrentScoresAsync(PipelineRun run, CancellationToken cancellationToken);
}

/// <summary>The <see cref="IDeclaredInputsStore"/> on the host's <see cref="IEngineDbContext"/>.</summary>
public sealed class EngineDeclaredInputsStore(IEngineDbContext db) : IDeclaredInputsStore
{
    public IAgentStageStore Stages { get; } = new EngineAgentStageStore(db);

    public Task<Artifact?> CurrentAsync(PipelineRun run, string key, CancellationToken cancellationToken) =>
        RunArtifactReads.CurrentAsync(db, run, key, cancellationToken);

    public Task<Artifact?> PinnedAsync(PipelineRun run, string key, CancellationToken cancellationToken) =>
        RunArtifactReads.PinnedAsync(db, run, key, cancellationToken);

    public Task<IReadOnlyList<Artifact>> AllVersionsAsync(PipelineRun run, string key, bool projectScope, CancellationToken cancellationToken) =>
        RunArtifactReads.AllVersionsAsync(db, run, key, projectScope, cancellationToken);

    public Task<string?> StoredFindingsAsync(PipelineRun run, Guid agentRunId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        return RunArtifactReads.StoredFindingsAsync(db, agentRunId, run.Id, cancellationToken);
    }

    public Task<IReadOnlyList<CurrentOutcome>> CurrentScoresAsync(PipelineRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        return RunArtifactReads.CurrentScoresAsync(db, run.Id, cancellationToken);
    }
}

/// <summary>
/// FR-509: what a declaration is resolved for: the run, its pinned definition, the stage whose guard or handler declares
/// <see cref="Inputs"/>, and (where an output is checked) the <see cref="Output"/> being checked.
/// </summary>
public sealed record InputRequest(PipelineRun Run, PipelineDefinition Definition, StageDefinition Stage, DeclaredInputs Inputs)
{
    /// <summary>The output a <c>validate</c>, <c>veto</c>, <c>stop</c> or <c>aggregate.disagreement</c> check runs on;
    /// <c>null</c> elsewhere (an <c>output</c> input is then <c>null</c>).</summary>
    public StageOutputFact? Output { get; init; }
}

/// <summary>
/// FR-509, §4.120: resolves a guard's or handler's declared inputs into one JSON object (<see cref="DeclaredInputsFact"/>).
/// "Current" is <see cref="RunArtifactReads.CurrentAsync"/> (for a project-scope artifact, the version the run pinned, as
/// every stage reads it, FR-352); <c>pinned</c> is the pinned version; <c>all</c> every locked or superseded version; a
/// <c>from_runs</c> list is <see cref="RunsInputs"/>'s and <c>aggregate</c> is <see cref="AggregateInputs"/>'s. A missing
/// optional input is <c>null</c>; a missing required one fails with <c>SOURCE_ARTIFACT_MISSING</c>
/// (<see cref="DeclaredInputValues.Build"/>).
/// </summary>
public sealed class InputResolver(IDeclaredInputsStore store, TimeProvider time)
{
    /// <summary>The declared inputs as JSON, or <c>SOURCE_ARTIFACT_MISSING</c>.</summary>
    public async Task<Result<JsonElement>> ResolveAsync(InputRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = time.GetUtcNow();
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        foreach (var input in request.Inputs.Entries)
        {
            data[input.Name] = await ReadAsync(request, input, now, cancellationToken);
        }

        return DeclaredInputValues.Build(request.Inputs, data);
    }

    /// <summary>
    /// <paramref name="facts"/> with the resolved <see cref="DeclaredInputsFact"/>; unchanged when <paramref name="inputs"/>
    /// is <c>null</c> (a guard or handler that declares none gets exactly what it got before). A missing required input
    /// fails the stage: a permanent <see cref="JobFailedException"/> with <c>SOURCE_ARTIFACT_MISSING</c>.
    /// </summary>
    public async Task<FactBag> WithInputsAsync(
        PipelineRun run, PipelineDefinition definition, StageDefinition stage, DeclaredInputs? inputs, StageOutputFact? output, FactBag facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (inputs is null)
        {
            return facts;
        }

        var resolved = await ResolveAsync(new InputRequest(run, definition, stage, inputs) { Output = output }, cancellationToken);
        return resolved.IsSuccess
            ? facts.With(new DeclaredInputsFact(resolved.Value))
            : throw new JobFailedException($"Can't run {stage.Id}: {resolved.Error!.Message}", transient: false, resolved.Error.Code);
    }

    private async Task<InputData> ReadAsync(InputRequest request, DeclaredInput input, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (run, definition) = (request.Run, request.Definition);
        switch (input.Kind)
        {
            case DeclaredInputKind.Output:
                // Parsed by the declared format of the artifact it is a version of (unknown: objects and arrays parse).
                return new InputData.Text(request.Output?.Content, definition.FindArtifact(request.Output?.ArtifactKey)?.Format);

            case DeclaredInputKind.Artifact:
                var artifact = definition.FindArtifact(input.Artifact);
                var projectScope = artifact?.Scope == ArtifactScope.Project;
                if (input.Version == InputVersion.All)
                {
                    var versions = await store.AllVersionsAsync(run, input.Artifact!, projectScope, cancellationToken);
                    return new InputData.Versions([.. versions.Select(v => (v.Version, v.Content))], artifact?.Format);
                }

                var version = input.Version == InputVersion.Pinned || projectScope
                    ? await store.PinnedAsync(run, input.Artifact!, cancellationToken)
                    : await store.CurrentAsync(run, input.Artifact!, cancellationToken);
                return new InputData.Text(version?.Content, artifact?.Format);

            case DeclaredInputKind.ParseError:
                // FR-619: why the current version can't be read as a JSON object (null when it can, or there is none).
                var current = definition.FindArtifact(input.Artifact)?.Scope == ArtifactScope.Project
                    ? await store.PinnedAsync(run, input.Artifact!, cancellationToken)
                    : await store.CurrentAsync(run, input.Artifact!, cancellationToken);
                return new InputData.ParseFailure(DeclaredInputValues.ParseProblem(input.Artifact!, current?.Content));

            case DeclaredInputKind.Fetch:
                // FR-620: filled in by the computation's stage once its data source has run.
                return new InputData.Pending();

            case DeclaredInputKind.FromRuns:
                var runs = input.FromRuns!;
                var list = await RunsInputs.LoadAsync(store.Stages, run, request.Stage with { FromRuns = [runs with { Position = 0 }] }, now, cancellationToken);
                return new InputData.Entries(list.Count > 0 ? list[0].Items : [], FormatOf(definition, runs));

            case DeclaredInputKind.Aggregate:
                var items = await AggregateInputs.ItemsAsync(store.Stages, run, definition, request.Stage.Id, cancellationToken);
                return new InputData.Entries(items, null);

            case DeclaredInputKind.Outcomes:
                return new InputData.Scores(await store.CurrentScoresAsync(run, cancellationToken));

            case DeclaredInputKind.Run:
                return new InputData.RunInfo(run.Id, run.StartedAt);

            case DeclaredInputKind.Now:
                return new InputData.Clock(now);

            default:
                // validator_warnings: the warnings stored on the agent run that produced the artifact's current version.
                var latest = await store.CurrentAsync(run, input.Artifact!, cancellationToken);
                var stored = latest?.AgentRunId is { } agentRunId ? await store.StoredFindingsAsync(run, agentRunId, cancellationToken) : null;
                return new InputData.Warnings(ValidatorWarning.Parse(stored));
        }
    }

    /// <summary>The format of a <c>from_runs</c> artifact when it is this pipeline's (else unknown: objects and arrays parse).</summary>
    private static ArtifactFormat? FormatOf(PipelineDefinition definition, RunsInputDefinition runs) =>
        string.Equals(runs.Pipeline, definition.Pipeline, StringComparison.Ordinal) ? definition.FindArtifact(runs.Artifact)?.Format : null;
}

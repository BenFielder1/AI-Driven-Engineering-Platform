using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Engine.Tests.Runs;

namespace Tevrin.Engine.Tests.Agents;

/// <summary>
/// FR-509 (M93b): an agent stage's <c>validate:</c> guard that declares inputs gets them, through the real
/// <see cref="AgentStageRunner"/>: here the <c>fixture-review</c> check stage gains a recording guard declaring the locked
/// draft, the output it checks and the run. The guard that declares none gets the facts it got before, with no
/// <see cref="DeclaredInputsFact"/>.
/// </summary>
public class DeclaredInputsRunnerTests
{
    private const string Recorder = "fixture.inputs-recorder";

    private static string WithRecorder(string yaml)
    {
        const string Validate = "      - { guard: fixture.report-consistent }\n";
        Assert.Contains(Validate, yaml, StringComparison.Ordinal);
        return yaml.Replace(
            Validate,
            Validate + $"      - {{ guard: {Recorder}, inputs: {{ draft: {{ artifact: draft }}, checked: output, run: run }} }}\n",
            StringComparison.Ordinal);
    }

    private static AgentStageHarness Harness(InputsRecorder recorder) => new(
        [
            new ScriptedResponder("drafter", AgentStageHarness.ValidDraft),
            new ScriptedResponder("checker", AgentStageHarness.ValidReport),
        ],
        WithRecorder,
        configure: services =>
        {
            services.AddSingleton(recorder);
            services.AddPipelineGuard<RecordingInputsGuard>(Recorder);
            services.AddScoped<IDeclaredInputsStore>(sp => new InMemoryDeclaredInputsStore((InMemoryAgentStageStore)sp.GetRequiredService<IAgentStageStore>()));
        });

    [Fact]
    public async Task FR509_a_validate_guard_receives_its_declared_inputs_from_the_runner()
    {
        var recorder = new InputsRecorder();
        using var harness = Harness(recorder);

        await harness.RunStageAsync("draft");
        var check = await harness.RunStageAsync("check");

        Assert.Equal(AgentStageEnd.Stored, check.End);
        var values = Assert.Single(recorder.Seen);
        Assert.Equal(["draft", "checked", "run"], values.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Plan", values.GetProperty("draft").GetProperty("title").GetString());
        Assert.True(values.GetProperty("checked").GetProperty("consistent").GetBoolean());
        Assert.Equal(harness.Run.Id.ToString(), values.GetProperty("run").GetProperty("id").GetString());
    }

    [Fact]
    public async Task FR509_a_missing_required_input_fails_the_attempt_with_SOURCE_ARTIFACT_MISSING()
    {
        var recorder = new InputsRecorder();
        using var harness = Harness(recorder);

        var failed = await Assert.ThrowsAsync<Runtime.Jobs.JobFailedException>(() => harness.RunStageAsync("check"));

        Assert.Equal(Domain.Common.EngineErrorCodes.SourceArtifactMissing, failed.ErrorCode);
        Assert.Empty(recorder.Seen);
    }
}

/// <summary>What <see cref="RecordingInputsGuard"/> was given, one JSON object per evaluation.</summary>
public sealed class InputsRecorder
{
    public List<JsonElement> Seen { get; } = [];
}

/// <summary>A guard that records its <see cref="DeclaredInputsFact"/> and passes.</summary>
public sealed class RecordingInputsGuard(InputsRecorder recorder) : IGuard
{
    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        recorder.Seen.Add(context.Facts.Get<DeclaredInputsFact>()!.Values);
        return Task.FromResult(GuardResult.Pass);
    }
}

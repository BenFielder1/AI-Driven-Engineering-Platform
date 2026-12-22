using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// A Fake Code Generator for steps that run at once: it tells the steps apart by their task (<see cref="Task"/>) and gives each
/// conversation the calls of its step. A conversation can be held in its first turn (<see cref="Hold"/>), so a test decides the
/// order of events without waiting for time to pass. Runs of a step are numbered from 1.
/// </summary>
public sealed partial class StepActors(Func<int, int, FakeToolCall[]> calls) : IFakeToolConversation, IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<(int Step, int Run), Gate> _gates = new();
    private readonly ConcurrentQueue<(int Step, int Run)> _starts = new();
    private readonly Dictionary<LlmRequest, (int Step, int Run)> _known = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _lock = new();

    public string Agent => SdlcAgents.CodeGenerator;

    /// <summary>The conversations in the order they started.</summary>
    public IReadOnlyList<(int Step, int Run)> Starts => [.. _starts];

    /// <summary>Set for a run whose provider fails after its first turn.</summary>
    public (int Step, int Run)? Crash { get; set; }

    /// <summary>The status of <see cref="Crash"/>.</summary>
    public int CrashStatus { get; set; } = 529;

    /// <summary>The task text a step must have to be recognised.</summary>
    public static string Task(int step) => $"Do part {step.ToString(CultureInfo.InvariantCulture)}.";

    /// <summary>Holds this run in its first turn until <see cref="Release"/>.</summary>
    public void Hold(int step, int run = 1) => _gates[(step, run)] = new Gate();

    public void Release(int step, int run = 1) => _gates[(step, run)].Open.Set();

    /// <summary>Completes when a held run is in its first turn.</summary>
    public System.Threading.Tasks.Task HeldAsync(int step, int run = 1) => _gates[(step, run)].Reached.Task.WaitAsync(Patience);

    /// <summary>Completes when a held run's call has been cancelled. The Fake model can't be interrupted, so it still has to be released.</summary>
    public System.Threading.Tasks.Task StoppedAsync(int step, int run = 1) => _gates[(step, run)].Stopped.Task.WaitAsync(Patience);

    /// <summary>The Fake model for these actors: tells them when a call is cancelled.</summary>
    public ILlmProvider Observe(FakeLlmProvider inner) => new ObservedProvider(inner, this);

    private void Cancelled(LlmRequest request)
    {
        lock (_lock)
        {
            if (_known.TryGetValue(request, out var run) && _gates.TryGetValue(run, out var gate))
            {
                gate.Stopped.TrySetResult();
            }
        }
    }

    public FakeToolTurn NextTurn(LlmToolRequest toolRequest, string reply)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        var me = Identify(toolRequest.Request);
        if (toolRequest.Exchanges.Count == 0)
        {
            if (_gates.TryGetValue(me, out var gate))
            {
                gate.Reached.TrySetResult();
                if (!gate.Open.Wait(Patience))
                {
                    throw new InvalidOperationException($"Run {me.Run} of step {me.Step} was never released.");
                }
            }

            return new FakeToolTurn(string.Empty, calls(me.Step, me.Run));
        }

        return Crash == me
            ? throw new LlmProviderException("The provider is gone.", transient: true, statusCode: CrashStatus)
            : FakeToolTurn.Answer("Done as asked.");
    }

    public void Dispose()
    {
        foreach (var gate in _gates.Values)
        {
            gate.Open.Set();
        }
    }

    private (int Step, int Run) Identify(LlmRequest request)
    {
        lock (_lock)
        {
            if (_known.TryGetValue(request, out var known))
            {
                return known;
            }

            var step = int.Parse(TaskText().Match(request.Messages[0].Content).Groups[1].Value, CultureInfo.InvariantCulture);
            var me = (step, _known.Values.Count(k => k.Step == step) + 1);
            _known[request] = me;
            _starts.Enqueue(me);
            return me;
        }
    }

    [GeneratedRegex(@"Do part (\d+)\.")]
    private static partial Regex TaskText();

    private sealed class Gate
    {
        public ManualResetEventSlim Open { get; } = new();

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ObservedProvider(FakeLlmProvider inner, StepActors actors) : ILlmProvider, IToolCallingLlmProvider
    {
        public LlmProvider Kind => inner.Kind;

        public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken) => inner.CompleteAsync(request, cancellationToken);

        public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) => inner.SupportsToolsAsync(request, cancellationToken);

        public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
        {
            using var stop = cancellationToken.Register(() => actors.Cancelled(toolRequest.Request));
            return await inner.CompleteTurnAsync(toolRequest, cancellationToken);
        }
    }
}

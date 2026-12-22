using System.Collections.Concurrent;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// FR-637: joins of one project happen one after the other in this process. Git's own compare-and-swap on the branch covers
/// a second host.
/// </summary>
public sealed class StepJoinTurns
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _turns = new();

    /// <summary>Waits for the project's turn; disposing the result gives it to the next step.</summary>
    public async Task<IDisposable> EnterAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var turn = _turns.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken);
        return new Turn(turn);
    }

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        private SemaphoreSlim? _turn = turn;

        public void Dispose() => Interlocked.Exchange(ref _turn, null)?.Release();
    }
}

/// <summary>
/// §4.137: the step jobs running in this process, so a rollback, a cascade or a deleted project can stop them and wait until
/// they have left their worktrees. On another host a step finds out at its next turn or save.
/// </summary>
public sealed partial class StepRunRegistry(ILogger<StepRunRegistry> logger)
{
    /// <summary>How long a stop waits for the steps to leave.</summary>
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<Guid, StepRun> _running = new();

    /// <summary>Registers a run of the step, after waiting for an earlier one to leave its worktree. Dispose it when done.</summary>
    public async Task<StepRun> EnterAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken)
    {
        while (true)
        {
            var run = new StepRun(this, projectId, stepId, cancellationToken);
            if (_running.TryAdd(stepId, run))
            {
                return run;
            }

            run.Discard();
            if (_running.TryGetValue(stepId, out var earlier))
            {
                await earlier.Left.WaitAsync(cancellationToken);
            }
        }
    }

    /// <summary>Stops the step if it runs here and waits for it to leave. Whether it was running.</summary>
    public async Task<bool> StopAsync(Guid stepId)
    {
        if (!_running.TryGetValue(stepId, out var run))
        {
            return false;
        }

        run.Stop();
        try
        {
            await run.Left.WaitAsync(StopTimeout);
        }
        catch (TimeoutException)
        {
            LogStillRunning(logger, stepId, StopTimeout.TotalSeconds);
        }

        return true;
    }

    /// <summary>Stops every step of the project that runs here.</summary>
    public Task StopProjectAsync(Guid projectId) =>
        Task.WhenAll(_running.Values.Where(r => r.ProjectId == projectId).Select(r => StopAsync(r.StepId)));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Step {StepId} was told to stop but still ran after {Seconds} s")]
    private static partial void LogStillRunning(ILogger logger, Guid stepId, double seconds);

    /// <summary>One run of a step's job in this process.</summary>
    public sealed class StepRun : IDisposable
    {
        private readonly StepRunRegistry _registry;
        private readonly CancellationTokenSource _cancellation;
        private readonly TaskCompletionSource _left = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Lock _gate = new();
        private bool _disposed;

        internal StepRun(StepRunRegistry registry, Guid projectId, Guid stepId, CancellationToken cancellationToken)
        {
            _registry = registry;
            (ProjectId, StepId) = (projectId, stepId);
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Token = _cancellation.Token;
        }

        public Guid ProjectId { get; }

        public Guid StepId { get; }

        /// <summary>Cancelled by the job's own token, or when the step is stopped.</summary>
        public CancellationToken Token { get; }

        /// <summary>Whether the step was stopped, rather than its job.</summary>
        public bool Stopped { get; private set; }

        internal Task Left => _left.Task;

        internal void Stop()
        {
            lock (_gate)
            {
                if (!_disposed)
                {
                    Stopped = true;
                    _cancellation.Cancel();
                }
            }
        }

        internal void Discard()
        {
            lock (_gate)
            {
                _disposed = true;
                _cancellation.Dispose();
            }
        }

        public void Dispose()
        {
            _registry._running.TryRemove(new KeyValuePair<Guid, StepRun>(StepId, this));
            Discard();
            _left.TrySetResult();
        }
    }
}

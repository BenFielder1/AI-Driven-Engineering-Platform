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

/// <summary>What <see cref="StepRunRegistry.StopAsync"/> found.</summary>
public enum StepStop
{
    /// <summary>Nothing runs the step in this process.</summary>
    NotRunning = 0,

    /// <summary>It ran and was told to stop; it has left its worktree, or didn't in time.</summary>
    Stopped = 1,

    /// <summary>The job that runs one step at a time works on it: that isn't interrupted, and removes the worktree itself.</summary>
    LeftAlone = 2,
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

    /// <summary>
    /// Registers a run of the step, after waiting for an earlier one to leave its worktree. Dispose it when done. With
    /// <paramref name="stoppable"/> false it only keeps others out: the job that runs one step at a time is never interrupted.
    /// </summary>
    public async Task<StepRun> EnterAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken, bool stoppable = true)
    {
        while (true)
        {
            var run = new StepRun(this, projectId, stepId, stoppable, cancellationToken);
            if (_running.TryAdd(stepId, run))
            {
                return run;
            }

            run.Discard();
            if (_running.TryGetValue(stepId, out var earlier))
            {
                LogWaiting(logger, stepId);
                await earlier.Left.WaitAsync(cancellationToken);
            }
        }
    }

    /// <summary>Stops the step if it runs here and waits for it to leave.</summary>
    public async Task<StepStop> StopAsync(Guid stepId)
    {
        if (!_running.TryGetValue(stepId, out var run))
        {
            return StepStop.NotRunning;
        }

        if (!run.Stoppable)
        {
            return StepStop.LeftAlone;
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

        return StepStop.Stopped;
    }

    /// <summary>Stops every step of the project that runs here.</summary>
    public Task StopProjectAsync(Guid projectId) =>
        Task.WhenAll(_running.Values.Where(r => r.ProjectId == projectId).Select(r => StopAsync(r.StepId)));

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepId} waits until its earlier run has left the worktree")]
    private static partial void LogWaiting(ILogger logger, Guid stepId);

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

        internal StepRun(StepRunRegistry registry, Guid projectId, Guid stepId, bool stoppable, CancellationToken cancellationToken)
        {
            _registry = registry;
            (ProjectId, StepId, Stoppable) = (projectId, stepId, stoppable);
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Token = _cancellation.Token;
        }

        public Guid ProjectId { get; }

        public Guid StepId { get; }

        internal bool Stoppable { get; }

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

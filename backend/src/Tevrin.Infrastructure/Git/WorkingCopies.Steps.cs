using System.Globalization;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Execution;

namespace Tevrin.Infrastructure.Git;

/// <summary>FR-630, FR-632, FR-633: <see cref="IStepCheckouts"/>, under the same project lock as the working copy.</summary>
internal sealed partial class WorkingCopies : IStepCheckouts
{
    private const string CheckpointMessage = "Tevrin step checkpoint";

    /// <summary>FR-632: in a checkpoint's message, the agent run that ended with all its edits in it.</summary>
    private const string FinishedRunTrailer = "Tevrin-Finished-Run: ";

    private string StepPathFor(Guid projectId, Guid stepId) =>
        Path.Combine(WorkspaceStore.StepsPathFor(workspaces.Root, projectId), stepId.ToString("N"));

    public Task<StepCheckout> OpenAsync(Guid projectId, Guid stepId, string baseCommit, CancellationToken cancellationToken)
    {
        RequireRevision(baseCommit);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var commit = await ResolveCoreAsync(root, baseCommit, cancellationToken)
                ?? throw new WorkingCopyException("The step's base commit is not in the working copy.");
            return await OpenCoreAsync(root, projectId, stepId, commit, cancellationToken);
        });
    }

    public Task<StepCheckout?> RestoreAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken) =>
        WithLockAsync<StepCheckout?>(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var reference = IStepCheckouts.CheckpointRef(stepId);
            if (await ResolveCoreAsync(root, reference, cancellationToken) is not { } checkpoint
                || await ResolveCoreAsync(root, $"{checkpoint}^", cancellationToken) is not { } baseCommit)
            {
                return null;
            }

            var checkout = await OpenCoreAsync(root, projectId, stepId, baseCommit, cancellationToken);

            // The checkpoint's files over a clean checkout; HEAD stays on the base commit.
            await CleanAsync(checkout.Path, cancellationToken);
            await RunAsync(checkout.Path, ["read-tree", "--reset", "-u", $"{checkpoint}^{{tree}}"], cancellationToken);
            LogStepRestored(logger, stepId, projectId, checkpoint);
            return checkout with { FinishedRun = await FinishedRunAsync(root, checkpoint, cancellationToken) };
        });

    public Task<string?> CheckpointAsync(Guid projectId, Guid stepId, IEnumerable<string> editedPaths, CancellationToken cancellationToken, Guid? finishedRun = null)
    {
        ArgumentNullException.ThrowIfNull(editedPaths);
        List<string> edited = [.. editedPaths.Select(PathRules.Normalize).Distinct(StringComparer.Ordinal)];
        return WithLockAsync<string?>(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var path = await RequireCheckoutAsync(projectId, stepId, cancellationToken);
            var reference = IStepCheckouts.CheckpointRef(stepId);
            var tree = await StageAsync(path, edited, cancellationToken);
            var head = (await RunAsync(path, ["rev-parse", "HEAD", "HEAD^{tree}"], cancellationToken)).StandardOutput
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tree == head[1])
            {
                await RunAsync(root, ["update-ref", "-d", reference], cancellationToken);
                return null;
            }

            if (await ResolveCoreAsync(root, reference, cancellationToken) is { } saved
                && await ResolveCoreAsync(root, $"{saved}^", cancellationToken) == head[0]
                && await TreeOfAsync(root, saved, cancellationToken) == tree
                && (finishedRun is null || await FinishedRunAsync(root, saved, cancellationToken) == finishedRun))
            {
                return saved;
            }

            string[] finished = finishedRun is { } run ? ["-m", $"{FinishedRunTrailer}{run:D}"] : [];
            var commit = (await RunAsync(path, ["commit-tree", tree, "-p", head[0], "-m", CheckpointMessage, .. finished], cancellationToken)).StandardOutput.Trim();
            await RunAsync(root, ["update-ref", reference, commit], cancellationToken);
            LogStepCheckpoint(logger, stepId, projectId, commit);
            return commit;
        });
    }

    public async Task<IReadOnlyList<WorkingFileContent>> ReadAsync(StepCheckout checkout, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkout);
        ArgumentNullException.ThrowIfNull(paths);

        // No lock: only the step itself changes its checkout.
        var files = new List<WorkingFileContent>();
        foreach (var path in paths.Select(PathRules.Normalize).Distinct(StringComparer.Ordinal))
        {
            files.Add(await ReadOneAsync(checkout.Path, path, cancellationToken));
        }

        return files;
    }

    public async Task<IReadOnlyList<StepFileChange>> ListChangesAsync(Guid projectId, Guid stepId, string baseCommit, CancellationToken cancellationToken)
    {
        RequireRevision(baseCommit);
        var (path, listed) = await WithLockAsync(projectId, async () =>
        {
            var checkout = await RequireCheckoutAsync(projectId, stepId, cancellationToken);
            var diff = await RunAsync(checkout, ["diff-index", "--cached", "--no-renames", "--name-status", "-z", baseCommit, "--"], cancellationToken);
            return (checkout, diff.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        });

        // "<status>\0<path>\0" per file. The texts are read outside the lock: only the step itself writes here.
        var changes = new List<StepFileChange>();
        for (var i = 0; i + 1 < listed.Length; i += 2)
        {
            var file = listed[i + 1];
            if (listed[i][0] == 'D')
            {
                changes.Add(new StepFileChange(file, StepFileChangeKind.Deleted, null));
                continue;
            }

            var kind = listed[i][0] == 'A' ? StepFileChangeKind.Added : StepFileChangeKind.Modified;
            var bytes = await File.ReadAllBytesAsync(Resolve(path, file, allowProtected: true), cancellationToken);
            changes.Add(Array.IndexOf(bytes, (byte)0) >= 0
                ? new StepFileChange(file, kind, null, Binary: true)
                : new StepFileChange(file, kind, new System.Text.UTF8Encoding(false).GetString(bytes)));
        }

        return [.. changes.OrderBy(c => c.Path, StringComparer.Ordinal)];
    }

    public Task<StepJoinResult> JoinAsync(
        Guid projectId, string branch, Guid stepId, string checkpoint, StepCommitMessage message, CancellationToken cancellationToken, string? expectedHead = null, StepJoinGuard? guard = null)
    {
        RequireBranchName(branch);
        RequireRevision(checkpoint);
        ArgumentNullException.ThrowIfNull(message);
        if (!message.Body.Contains(CodeGeneration.StepTrailerLine(stepId), StringComparison.Ordinal))
        {
            throw new ArgumentException("The message must carry the step's trailer.", nameof(message));
        }

        return WithLockAsync(projectId, () => guard is null ? JoinCoreAsync() : guard(JoinCoreAsync));

        async Task<StepJoinResult> JoinCoreAsync()
        {
            var root = RequireRepository(projectId);
            if (await FindCoreAsync(root, branch, stepId, cancellationToken) is { } existing)
            {
                LogAlreadyCommitted(logger, projectId, stepId, existing.Sha);
                return new StepJoinResult(StepJoinStatus.AlreadyJoined, existing, []);
            }

            var reference = $"refs/heads/{branch}";
            var head = await ResolveCoreAsync(root, reference, cancellationToken)
                ?? throw new WorkingCopyException($"The branch '{branch}' doesn't exist in the working copy.");
            if (expectedHead is not null && head != expectedHead)
            {
                return new StepJoinResult(StepJoinStatus.BranchMoved, null, []);
            }

            var change = await ResolveCoreAsync(root, checkpoint, cancellationToken);
            if (change is null || await ResolveCoreAsync(root, $"{change}^", cancellationToken) is not { } baseCommit)
            {
                throw new WorkingCopyException("The step's checkpoint is not in the working copy.");
            }

            // A branch that was rolled back past the base commit would get the rolled-back commits again from a merge.
            if (!(await RunAsync(root, ["merge-base", "--is-ancestor", baseCommit, head], cancellationToken, allowFailure: true)).Succeeded)
            {
                LogStepDoesNotApply(logger, stepId, projectId, 0);
                return new StepJoinResult(StepJoinStatus.DoesNotApply, null, []);
            }

            var (tree, conflicts) = await MergeTreeAsync(root, head, change, cancellationToken);
            if (tree is null)
            {
                LogStepDoesNotApply(logger, stepId, projectId, conflicts.Count);
                return new StepJoinResult(StepJoinStatus.DoesNotApply, null, conflicts);
            }

            var commit = (await RunAsync(root, ["commit-tree", tree, "-p", head, "-m", message.Subject, "-m", message.Body], cancellationToken)).StandardOutput.Trim();

            // On the branch first, then the files: an interruption between the two leaves differences the next operation discards.
            await DiscardLeftoversAsync(root, cancellationToken);
            var checkedOut = await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
            if (!checkedOut.Succeeded || checkedOut.StandardOutput.Trim() != branch)
            {
                await RunAsync(root, ["checkout", "-q", branch, "--"], cancellationToken);
            }

            await RunAsync(root, ["update-ref", reference, commit, head], cancellationToken);
            await RunAsync(root, ["reset", "--hard", "-q"], CancellationToken.None);
            LogCommitted(logger, projectId, stepId, commit, branch);
            var joined = await FindCoreAsync(root, branch, stepId, CancellationToken.None);
            return new StepJoinResult(StepJoinStatus.Joined, joined! with { AlreadyCommitted = false }, []);
        }
    }

    public Task<StepJoinPreview> PreviewJoinAsync(Guid projectId, string branch, string checkpoint, CancellationToken cancellationToken)
    {
        RequireBranchName(branch);
        RequireRevision(checkpoint);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var head = await ResolveCoreAsync(root, $"refs/heads/{branch}", cancellationToken)
                ?? throw new WorkingCopyException($"The branch '{branch}' doesn't exist in the working copy.");
            var baseCommit = await ResolveCoreAsync(root, $"{checkpoint}^", cancellationToken)
                ?? throw new WorkingCopyException("The step's checkpoint is not in the working copy.");
            if (!(await RunAsync(root, ["merge-base", "--is-ancestor", baseCommit, head], cancellationToken, allowFailure: true)).Succeeded)
            {
                return new StepJoinPreview(head, null, []);
            }

            var (tree, conflicts) = await MergeTreeAsync(root, head, checkpoint, cancellationToken);
            return tree is null
                ? new StepJoinPreview(head, null, conflicts)
                : new StepJoinPreview(head, await TreeChangesAsync(root, head, tree, cancellationToken), []);
        });
    }

    /// <summary>The files that differ between two trees, sorted, with their complete text in <paramref name="tree"/>.</summary>
    private async Task<IReadOnlyList<StepFileChange>> TreeChangesAsync(string root, string from, string tree, CancellationToken cancellationToken)
    {
        // "<status>\0<path>\0" per file.
        var listed = (await RunAsync(root, ["diff-tree", "-r", "--no-renames", "--name-status", "-z", from, tree], cancellationToken))
            .StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var changes = new List<StepFileChange>();
        for (var i = 0; i + 1 < listed.Length; i += 2)
        {
            var file = listed[i + 1];
            if (listed[i][0] == 'D')
            {
                changes.Add(new StepFileChange(file, StepFileChangeKind.Deleted, null));
                continue;
            }

            var text = (await RunAsync(root, ["show", $"{tree}:{file}"], cancellationToken)).StandardOutput;
            var kind = listed[i][0] == 'A' ? StepFileChangeKind.Added : StepFileChangeKind.Modified;
            changes.Add(text.Contains('\0', StringComparison.Ordinal)
                ? new StepFileChange(file, kind, null, Binary: true)
                : new StepFileChange(file, kind, text));
        }

        return [.. changes.OrderBy(c => c.Path, StringComparer.Ordinal)];
    }

    /// <summary>FR-632: the run a checkpoint records as finished (<see cref="FinishedRunTrailer"/>), or <c>null</c>.</summary>
    private async Task<Guid?> FinishedRunAsync(string root, string checkpoint, CancellationToken cancellationToken)
    {
        var message = (await RunAsync(root, ["log", "-1", "--format=%B", checkpoint, "--"], cancellationToken)).StandardOutput;
        var line = message.Split('\n', StringSplitOptions.TrimEntries).FirstOrDefault(l => l.StartsWith(FinishedRunTrailer, StringComparison.Ordinal));
        return line is not null && Guid.TryParseExact(line[FinishedRunTrailer.Length..], "D", out var run) ? run : null;
    }

    public Task DropAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken) =>
        WithLockAsync(projectId, async () =>
        {
            await RemoveCheckoutAsync(projectId, StepPathFor(projectId, stepId), cancellationToken);
            if (IsRepository(projectId))
            {
                await RunAsync(PathFor(projectId), ["update-ref", "-d", IStepCheckouts.CheckpointRef(stepId)], cancellationToken);
            }

            return 0;
        });

    public async Task<int> RemoveLeftoversAsync(CancellationToken cancellationToken)
    {
        var removed = 0;
        var steps = WorkspaceStore.StepsRoot(workspaces.Root);
        foreach (var project in Directory.Exists(steps) ? Directory.GetDirectories(steps) : [])
        {
            if (!Guid.TryParseExact(Path.GetFileName(project), "N", out var projectId))
            {
                continue;
            }

            try
            {
                removed += await WithLockAsync(projectId, async () =>
                {
                    var count = 0;
                    foreach (var checkout in Directory.GetDirectories(project))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        count += await RemoveCheckoutAsync(projectId, checkout, cancellationToken) ? 1 : 0;
                    }

                    if (!Directory.EnumerateFileSystemEntries(project).Any())
                    {
                        Directory.Delete(project);
                    }

                    return count;
                });
            }
            catch (Exception ex) when (ex is GitCommandException or IOException or UnauthorizedAccessException)
            {
                LogLeftoversFailed(logger, ex, projectId);
            }
        }

        if (removed > 0)
        {
            LogLeftoversRemoved(logger, removed);
        }

        return removed;
    }

    // ------------------------------------------------------------------ under the project lock

    private async Task<StepCheckout> OpenCoreAsync(string root, Guid projectId, Guid stepId, string commit, CancellationToken cancellationToken)
    {
        var path = StepPathFor(projectId, stepId);
        if (await CheckoutHeadAsync(path, cancellationToken) is { } head)
        {
            if (head == commit)
            {
                return new StepCheckout(projectId, stepId, path, commit, Reused: true);
            }

            await CleanAsync(path, cancellationToken);
            await RunAsync(path, ["checkout", "-q", "--detach", commit, "--"], cancellationToken);
            return new StepCheckout(projectId, stepId, path, commit, Reused: false);
        }

        await RemoveCheckoutAsync(projectId, path, cancellationToken);
        if (Directory.Exists(path))
        {
            throw new WorkingCopyException("The step's earlier checkout could not be removed.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await RunAsync(root, ["worktree", "add", "-q", "--force", "--detach", path, commit], cancellationToken);
        LogStepOpened(logger, stepId, projectId, commit);
        return new StepCheckout(projectId, stepId, path, commit, Reused: false);
    }

    /// <summary>
    /// The commit a step's checkout is on, or <c>null</c> when there is no usable one. Its <c>.git</c> must be the file of a
    /// worktree: without it git would look for a repository in the folders above.
    /// </summary>
    private async Task<string?> CheckoutHeadAsync(string path, CancellationToken cancellationToken) =>
        File.Exists(Path.Combine(path, ".git")) ? await ResolveCoreAsync(path, "HEAD", cancellationToken) : null;

    private async Task<string> RequireCheckoutAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken)
    {
        var path = StepPathFor(projectId, stepId);
        return await CheckoutHeadAsync(path, cancellationToken) is null
            ? throw new WorkingCopyException("The step has no checkout.")
            : path;
    }

    private async Task CleanAsync(string path, CancellationToken cancellationToken)
    {
        await RunAsync(path, ["reset", "--hard", "-q"], cancellationToken);
        await RunAsync(path, ["clean", "-ffdxq"], cancellationToken);
    }

    /// <summary>
    /// The checkout's index with <paramref name="edited"/> brought up to date, as a tree. Ignored files count too: the step
    /// wrote them. A file the repository tracks as a symbolic link is an ordinary file here (<c>core.symlinks=false</c>); once the
    /// step changes it, it is recorded as one, so a step can't make a link point elsewhere.
    /// </summary>
    private async Task<string> StageAsync(string path, IReadOnlyList<string> edited, CancellationToken cancellationToken)
    {
        var present = edited.ToLookup(file => File.Exists(Path.Combine(path, file)));
        if (present[false].Any())
        {
            await RunAsync(path, ["--literal-pathspecs", "rm", "--cached", "--force", "--quiet", "--ignore-unmatch", "--", .. present[false]], cancellationToken);
        }

        if (present[true].Any())
        {
            await RunAsync(path, ["--literal-pathspecs", "add", "--force", "--", .. present[true]], cancellationToken);
        }

        // ":<old mode> <new mode> <old id> <new id> <status>\0<path>\0"
        var changed = (await RunAsync(path, ["diff-index", "--cached", "--no-renames", "--no-abbrev", "--raw", "-z", "HEAD", "--"], cancellationToken))
            .StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < changed.Length; i += 2)
        {
            var fields = changed[i].Split(' ');
            if (fields[1] == "120000")
            {
                await RunAsync(path, ["update-index", "--cacheinfo", $"100644,{fields[3]},{changed[i + 1]}"], cancellationToken);
            }
        }

        return (await RunAsync(path, ["write-tree"], cancellationToken)).StandardOutput.Trim();
    }

    private async Task<string> TreeOfAsync(string root, string commit, CancellationToken cancellationToken) =>
        (await RunAsync(root, ["rev-parse", $"{commit}^{{tree}}"], cancellationToken)).StandardOutput.Trim();

    /// <summary>
    /// The tree of <paramref name="change"/> merged onto <paramref name="head"/>, or the conflicting paths. It only writes
    /// objects, no index or files. Renames aren't followed, so a change never lands in a file the step didn't name.
    /// </summary>
    private async Task<(string? Tree, IReadOnlyList<string> Conflicts)> MergeTreeAsync(string root, string head, string change, CancellationToken cancellationToken)
    {
        var merged = await RunAsync(
            root, ["-c", "merge.renames=false", "merge-tree", "--write-tree", "--no-messages", "--name-only", "-z", head, change], cancellationToken, allowFailure: true);
        var parts = merged.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return merged.ExitCode switch
        {
            0 when parts.Length > 0 => (parts[0], []),
            1 when parts.Length > 0 => (null, [.. parts.Skip(1).Distinct(StringComparer.Ordinal)]),
            _ => throw new GitCommandException(
                $"git merge-tree failed (exit {merged.ExitCode.ToString(CultureInfo.InvariantCulture)}): {merged.StandardError.Trim()[..Math.Min(500, merged.StandardError.Trim().Length)]}"),
        };
    }

    /// <summary>Removes a checkout folder and git's record of it; <c>false</c> when there was none or it couldn't be deleted (logged).</summary>
    private async Task<bool> RemoveCheckoutAsync(Guid projectId, string path, CancellationToken cancellationToken)
    {
        var existed = Directory.Exists(path);
        var repository = IsRepository(projectId);
        if (existed && repository)
        {
            // Fails for a folder git doesn't know; it is deleted below then.
            await RunAsync(PathFor(projectId), ["worktree", "remove", "--force", "--force", path], cancellationToken, allowFailure: true);
        }

        var deleted = true;
        try
        {
            WorkspaceStore.DeleteDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            deleted = false;
            LogCheckoutNotDeleted(logger, ex, projectId);
        }

        if (repository)
        {
            await RunAsync(PathFor(projectId), ["worktree", "prune", "--expire=now"], cancellationToken, allowFailure: true);
        }

        return existed && deleted;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Opened a checkout for step {StepId} of project {ProjectId} at {Commit}")]
    private static partial void LogStepOpened(ILogger logger, Guid stepId, Guid projectId, string commit);

    [LoggerMessage(Level = LogLevel.Information, Message = "Restored step {StepId} of project {ProjectId} from its checkpoint {Commit}")]
    private static partial void LogStepRestored(ILogger logger, Guid stepId, Guid projectId, string commit);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Saved a checkpoint of step {StepId} of project {ProjectId} as {Commit}")]
    private static partial void LogStepCheckpoint(ILogger logger, Guid stepId, Guid projectId, string commit);

    [LoggerMessage(Level = LogLevel.Information, Message = "The change of step {StepId} of project {ProjectId} doesn't apply to the branch ({Count} conflicting files); nothing was changed")]
    private static partial void LogStepDoesNotApply(ILogger logger, Guid stepId, Guid projectId, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete a step checkout of project {ProjectId}; it is tried again at the next start")]
    private static partial void LogCheckoutNotDeleted(ILogger logger, Exception exception, Guid projectId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed {Count} step checkouts left by an earlier process")]
    private static partial void LogLeftoversRemoved(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove the left-over step checkouts of project {ProjectId}")]
    private static partial void LogLeftoversFailed(ILogger logger, Exception exception, Guid projectId);
}

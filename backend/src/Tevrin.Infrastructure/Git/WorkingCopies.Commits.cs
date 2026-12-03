using System.Text;
using Tevrin.Domain.Execution;

namespace Tevrin.Infrastructure.Git;

internal sealed partial class WorkingCopies
{
    public Task<StepCommitResult?> FindStepCommitAsync(Guid projectId, string branch, Guid stepId, CancellationToken cancellationToken)
    {
        RequireBranchName(branch);
        return WithLockAsync(projectId, () => FindCoreAsync(RequireRepository(projectId), branch, stepId, cancellationToken));
    }

    public Task<StepCommitResult> CommitStepAsync(
        Guid projectId, string branch, Guid stepId, IReadOnlyList<ProducedFile> files, StepCommitMessage message, CancellationToken cancellationToken)
    {
        RequireBranchName(branch);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(message);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            if (await FindCoreAsync(root, branch, stepId, cancellationToken) is { } existing)
            {
                LogAlreadyCommitted(logger, projectId, stepId, existing.Sha);
                return existing;
            }

            await DiscardLeftoversAsync(root, cancellationToken);
            var head = await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
            if (!head.Succeeded || head.StandardOutput.Trim() != branch)
            {
                await RunAsync(root, ["checkout", "-q", branch, "--"], cancellationToken);
            }

            var written = new List<CommittedFile>();
            foreach (var file in files)
            {
                var relative = PathRules.Normalize(file.Path);
                var full = Resolve(root, relative, allowProtected: true);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllTextAsync(full, file.Content, new UTF8Encoding(false), cancellationToken);
                written.Add(new CommittedFile(relative, file.Content));
            }

            if (written.Count > 0)
            {
                await RunAsync(root, ["--literal-pathspecs", "add", "--", .. written.Select(f => f.Path)], cancellationToken);
            }

            await RunAsync(root, ["commit", "-q", "--no-verify", "--allow-empty", "-m", message.Subject, "-m", message.Body], cancellationToken);
            var sha = (await RunAsync(root, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
            LogCommitted(logger, projectId, stepId, sha, branch);
            return new StepCommitResult(sha, false, written);
        });
    }

    public Task<MergeResult> MergeIntoDefaultAsync(Guid projectId, string defaultBranch, string branch, string message, CancellationToken cancellationToken)
    {
        RequireBranchName(defaultBranch);
        RequireBranchName(branch);
        ArgumentException.ThrowIfNullOrEmpty(message);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            foreach (var name in new[] { defaultBranch, branch })
            {
                if (!await RefExistsAsync(root, name, cancellationToken))
                {
                    throw new WorkingCopyException($"The branch '{name}' doesn't exist in the working copy.");
                }
            }

            await DiscardLeftoversAsync(root, cancellationToken);
            await RunAsync(root, ["checkout", "-q", defaultBranch, "--"], cancellationToken);
            try
            {
                var merge = await RunAsync(
                    root, ["merge", "--no-ff", "--no-edit", "--no-verify", "-m", message, $"refs/heads/{branch}"], cancellationToken, allowFailure: true);
                if (!merge.Succeeded)
                {
                    var conflicts = await UnmergedAsync(root, cancellationToken);
                    await RunAsync(root, ["merge", "--abort"], cancellationToken, allowFailure: true);
                    if (conflicts.Count == 0)
                    {
                        var error = merge.StandardError.Trim();
                        throw new GitCommandException($"git merge failed (exit {merge.ExitCode}): {(error.Length > 500 ? error[..500] : error)}");
                    }

                    LogMergeConflict(logger, projectId, conflicts.Count);
                    return MergeResult.Conflicted(conflicts);
                }

                var sha = (await RunAsync(root, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
                LogMerged(logger, projectId, branch, defaultBranch, sha);
                return MergeResult.Success(sha);
            }
            finally
            {
                // Whatever happened, leave a clean working copy on the project branch (execution and review read it).
                await DiscardLeftoversAsync(root, CancellationToken.None);
                await RunAsync(root, ["checkout", "-q", branch, "--"], CancellationToken.None, allowFailure: true);
            }
        });
    }

    public Task<IReadOnlyList<string>> TrialMergeConflictsAsync(Guid projectId, string baseRef, string headRef, CancellationToken cancellationToken)
    {
        RequireRevision(baseRef);
        RequireRevision(headRef);
        return WithLockAsync<IReadOnlyList<string>>(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var previous = await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
            await DiscardLeftoversAsync(root, cancellationToken);
            await RunAsync(root, ["checkout", "-q", "--detach", baseRef, "--"], cancellationToken);
            try
            {
                var merge = await RunAsync(root, ["merge", "--no-commit", "--no-ff", "--no-verify", headRef], cancellationToken, allowFailure: true);
                IReadOnlyList<string> conflicts = merge.Succeeded ? [] : await UnmergedAsync(root, cancellationToken);
                await RunAsync(root, ["merge", "--abort"], cancellationToken, allowFailure: true);
                return conflicts;
            }
            finally
            {
                await DiscardLeftoversAsync(root, CancellationToken.None);
                if (previous.Succeeded)
                {
                    await RunAsync(root, ["checkout", "-q", previous.StandardOutput.Trim(), "--"], CancellationToken.None, allowFailure: true);
                }
            }
        });
    }

    public Task<string?> ResolveCommitAsync(Guid projectId, string revision, CancellationToken cancellationToken)
    {
        RequireRevision(revision);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<string?>(null);
        }

        return WithLockAsync(projectId, () => ResolveCoreAsync(PathFor(projectId), revision, cancellationToken));
    }

    public Task<bool> IsAncestorAsync(Guid projectId, string ancestor, string descendant, CancellationToken cancellationToken)
    {
        RequireRevision(ancestor);
        RequireRevision(descendant);
        if (!IsRepository(projectId))
        {
            return Task.FromResult(false);
        }

        return WithLockAsync(projectId, async () =>
            (await RunAsync(PathFor(projectId), ["merge-base", "--is-ancestor", ancestor, descendant], cancellationToken, allowFailure: true)).Succeeded);
    }

    /// <summary>The longest first-parent history searched for the merge commit.</summary>
    public const int MaxFirstParentCommits = 20_000;

    public Task<string?> FindMergeCommitAsync(Guid projectId, string defaultRef, string head, CancellationToken cancellationToken)
    {
        RequireRevision(defaultRef);
        RequireRevision(head);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<string?>(null);
        }

        return WithLockAsync(projectId, async () =>
        {
            var root = PathFor(projectId);
            if (await ResolveCoreAsync(root, head, cancellationToken) is not { } headSha
                || !(await RunAsync(root, ["merge-base", "--is-ancestor", headSha, defaultRef], cancellationToken, allowFailure: true)).Succeeded)
            {
                return null;
            }

            // The first-parent chain of the default branch down to (not into) the head's history, newest first. Containing the
            // head is monotonic along it, so a binary search finds the oldest commit that contains it: the merge.
            var listed = await RunAsync(
                root,
                ["rev-list", "--first-parent", $"--max-count={MaxFirstParentCommits.ToString(System.Globalization.CultureInfo.InvariantCulture)}", defaultRef, $"^{headSha}"],
                cancellationToken);
            var chain = listed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (chain.Length == 0)
            {
                return headSha; // the default branch is at the head (fast-forward)
            }

            int low = 0, high = chain.Length - 1, oldest = -1;
            while (low <= high)
            {
                var middle = low + ((high - low) / 2);
                if ((await RunAsync(root, ["merge-base", "--is-ancestor", headSha, chain[middle]], cancellationToken, allowFailure: true)).Succeeded)
                {
                    oldest = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (oldest < 0)
            {
                return headSha;
            }

            // A fast-forward put the head itself on the chain: its first child there contains it through its first parent.
            var firstParent = await ResolveCoreAsync(root, $"{chain[oldest]}^1", cancellationToken);
            return firstParent == headSha ? headSha : chain[oldest];
        });
    }

    public Task<ReleaseTagRef?> TagAsync(Guid projectId, string tag, CancellationToken cancellationToken)
    {
        RequireTagName(tag);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<ReleaseTagRef?>(null);
        }

        return WithLockAsync<ReleaseTagRef?>(projectId, async () =>
            await ResolveCoreAsync(PathFor(projectId), $"refs/tags/{tag}", cancellationToken) is { } commit ? new ReleaseTagRef(tag, commit) : null);
    }

    public Task CreateTagAsync(Guid projectId, string tag, string commit, string message, CancellationToken cancellationToken)
    {
        RequireTagName(tag);
        RequireRevision(commit);
        ArgumentException.ThrowIfNullOrEmpty(message);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var existing = await ResolveCoreAsync(root, $"refs/tags/{tag}", cancellationToken);
            if (existing is not null)
            {
                if (existing == await ResolveCoreAsync(root, commit, cancellationToken))
                {
                    return 0;
                }

                await RunAsync(root, ["tag", "-d", tag], cancellationToken);
            }

            await RunAsync(root, ["tag", "-a", tag, "-m", message, commit], cancellationToken);
            LogTagged(logger, projectId, tag, commit);
            return 0;
        });
    }

    public Task<RemoteReleaseTags> RemoteTagAsync(Guid projectId, string tag, GitRemote remote, CancellationToken cancellationToken)
    {
        RequireTagName(tag);
        ArgumentNullException.ThrowIfNull(remote);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var listed = await git.RunAsync(root, ["ls-remote", "--tags", GitRemote.Name, $"refs/tags/{tag}"], remote.ConfigEnvironment, cancellationToken);
            if (!listed.Succeeded)
            {
                return new RemoteReleaseTags(false, [], Redacted(listed, remote));
            }

            // "<sha>\trefs/tags/<tag>" and, for an annotated tag, "<commit>\trefs/tags/<tag>^{}" (the peeled commit).
            string? direct = null;
            string? peeled = null;
            foreach (var line in listed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = line.Split('\t', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                if (parts[1] == $"refs/tags/{tag}")
                {
                    direct = parts[0];
                }
                else if (parts[1] == $"refs/tags/{tag}^{{}}")
                {
                    peeled = parts[0];
                }
            }

            if (direct is null)
            {
                return new RemoteReleaseTags(true, [], null);
            }

            var fetched = await git.RunAsync(
                root, ["fetch", "-q", "--no-tags", GitRemote.Name, $"+refs/tags/{tag}:refs/tags/{tag}"], remote.ConfigEnvironment, cancellationToken);
            return fetched.Succeeded
                ? new RemoteReleaseTags(true, [new ReleaseTagRef(tag, peeled ?? direct)], null)
                : new RemoteReleaseTags(false, [], Redacted(fetched, remote));
        });
    }

    public Task<GitCommandResult> PushTagAsync(Guid projectId, string tag, GitRemote remote, CancellationToken cancellationToken)
    {
        RequireTagName(tag);
        ArgumentNullException.ThrowIfNull(remote);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var result = await git.RunAsync(
                root, ["push", "--porcelain", "--no-verify", GitRemote.Name, $"refs/tags/{tag}:refs/tags/{tag}"], remote.ConfigEnvironment, cancellationToken);
            if (result.Succeeded)
            {
                LogTagPushed(logger, projectId, tag);
            }

            return Redacted(result, remote);
        });
    }
}

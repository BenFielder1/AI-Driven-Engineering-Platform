using System.Text;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Execution;

namespace Tevrin.Infrastructure.Git;

internal sealed partial class WorkingCopies
{
    private static GitCommandResult Redacted(GitCommandResult result, GitRemote remote) =>
        result with { StandardError = remote.Redact(result.StandardError), StandardOutput = remote.Redact(result.StandardOutput) };

    private async Task<string?> ResolveCoreAsync(string root, string revision, CancellationToken cancellationToken)
    {
        var resolved = await RunAsync(root, ["rev-parse", "--verify", "--quiet", $"{revision}^{{commit}}"], cancellationToken, allowFailure: true);
        return resolved.Succeeded ? resolved.StandardOutput.Trim() : null;
    }

    /// <summary>The unmerged (conflicting) paths of the merge in progress, in git's order.</summary>
    private async Task<IReadOnlyList<string>> UnmergedAsync(string root, CancellationToken cancellationToken)
    {
        var unmerged = await RunAsync(root, ["diff", "--name-only", "--diff-filter=U", "-z"], cancellationToken, allowFailure: true);
        return [.. unmerged.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)];
    }

    private static void RequireTagName(string tag)
    {
        if (!Domain.Releases.ReleaseRules.IsReleaseTag(tag))
        {
            throw new WorkingCopyException("The tag name is not a release tag.");
        }
    }

    /// <summary>A revision passed to git: a commit id or a fully qualified ref, never something git could read as an option.</summary>
    private static void RequireRevision(string revision)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        var commitId = revision.Length is >= 7 and <= 64 && revision.All(char.IsAsciiHexDigitLower);
        var qualifiedRef = revision.StartsWith("refs/", StringComparison.Ordinal)
            && !revision.Contains("..", StringComparison.Ordinal)
            && revision.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.');
        if (!commitId && !qualifiedRef)
        {
            throw new WorkingCopyException("The revision is not a commit id or a qualified ref.");
        }
    }

    private async Task<StepCommitResult?> FindCoreAsync(string root, string branch, Guid stepId, CancellationToken cancellationToken)
    {
        if (!await RefExistsAsync(root, branch, cancellationToken))
        {
            return null;
        }

        var log = await RunAsync(
            root,
            // FR-369: either trailer (several --grep patterns match any); a pre-0.8.0 commit carries AIDE-Step-Id.
            ["log", $"refs/heads/{branch}", "--fixed-strings", .. Domain.Execution.CodeGeneration.StepTrailerLines(stepId).Select(line => $"--grep={line}"), "--format=%H", "--"],
            cancellationToken);
        var sha = log.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (sha is null)
        {
            return null;
        }

        var names = await RunAsync(root, ["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "--root", sha], cancellationToken);
        var files = new List<CommittedFile>();
        var deleted = new List<string>();
        foreach (var path in names.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var shown = await RunAsync(root, ["show", $"{sha}:{path}"], cancellationToken, allowFailure: true);
            if (shown.Succeeded)
            {
                files.Add(new CommittedFile(path, shown.StandardOutput));
            }
            else
            {
                deleted.Add(path); // FR-630: named by the commit but not in it
            }
        }

        return new StepCommitResult(sha, true, files) { DeletedPaths = deleted };
    }

    private async Task CheckoutCoreAsync(string root, string defaultBranch, string branch, CancellationToken cancellationToken)
    {
        if (!await RefExistsAsync(root, branch, cancellationToken))
        {
            if (!await RefExistsAsync(root, defaultBranch, cancellationToken))
            {
                throw new WorkingCopyException($"The default branch '{defaultBranch}' doesn't exist in the working copy.");
            }

            await RunAsync(root, ["branch", branch, $"refs/heads/{defaultBranch}"], cancellationToken);
        }

        await DiscardLeftoversAsync(root, cancellationToken);
        var head = await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
        if (!head.Succeeded || head.StandardOutput.Trim() != branch)
        {
            await RunAsync(root, ["checkout", "-q", branch, "--"], cancellationToken);
        }
    }

    /// <summary>
    /// Drops uncommitted changes and untracked files (e.g. left by a step that crashed between writing and committing), so
    /// they never reach a prompt or a commit. Runs under the project lock, through the hardened git command (no hooks).
    /// </summary>
    private async Task DiscardLeftoversAsync(string root, CancellationToken cancellationToken)
    {
        if (!(await RunAsync(root, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken, allowFailure: true)).Succeeded)
        {
            return;
        }

        await RunAsync(root, ["reset", "--hard", "-q"], cancellationToken);
        await RunAsync(root, ["clean", "-fdq"], cancellationToken);
    }

    private async Task<bool> RefExistsAsync(string root, string branch, CancellationToken cancellationToken, bool qualified = false) =>
        (await RunAsync(root, ["rev-parse", "--verify", "--quiet", qualified ? branch : $"refs/heads/{branch}"], cancellationToken, allowFailure: true)).Succeeded;

    private static async Task<WorkingFileContent> ReadOneAsync(string root, string path, CancellationToken cancellationToken, bool allowProtected = true)
    {
        string full;
        try
        {
            full = Resolve(root, path, allowProtected);
        }
        catch (WorkingCopyException)
        {
            return new WorkingFileContent(path, WorkingFileState.Missing);
        }

        var info = new FileInfo(full);
        if (!info.Exists)
        {
            return new WorkingFileContent(path, WorkingFileState.Missing);
        }

        if (info.Length > Domain.Execution.CodeGeneration.MaxExistingFileBytes)
        {
            return new WorkingFileContent(path, WorkingFileState.TooLarge, Length: info.Length);
        }

        var bytes = await File.ReadAllBytesAsync(full, cancellationToken);
        return Array.IndexOf(bytes, (byte)0) >= 0
            ? new WorkingFileContent(path, WorkingFileState.Binary, Length: bytes.Length)
            : new WorkingFileContent(path, WorkingFileState.Present, new UTF8Encoding(false).GetString(bytes), bytes.Length);
    }

    /// <summary>
    /// The full path of a repository-relative path: refused when unsafe (<see cref="PathRules.IsUnsafe"/>, which includes
    /// any <c>.git</c> segment), outside the working copy, or reached through a symbolic link or junction.
    /// </summary>
    internal static string Resolve(string root, string relative, bool allowProtected)
    {
        var normalized = PathRules.Normalize(relative);
        if (PathRules.IsUnsafe(normalized) || (!allowProtected && PathRules.IsProtected(normalized)))
        {
            throw new WorkingCopyException($"'{normalized}' is not a safe repository path.");
        }

        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.GetFullPath(Path.Combine(rootFull, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsUnder(full, rootFull))
        {
            throw new WorkingCopyException($"'{normalized}' resolves outside the working copy.");
        }

        // Defence in depth behind PathRules: whatever aliasing the file system applies (trailing dots or spaces, case),
        // the resolved path must not be the repository's .git or anything inside it.
        var dotGit = Path.Combine(rootFull, ".git");
        if (string.Equals(full, dotGit, PathComparison) || IsUnder(full, dotGit))
        {
            throw new WorkingCopyException($"'{normalized}' resolves into the repository's .git directory.");
        }

        var current = rootFull;
        foreach (var segment in normalized.Split('/'))
        {
            current = Path.Combine(current, segment);
            FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is not null || (entry.Exists && IsLink(entry)))
            {
                throw new WorkingCopyException($"'{normalized}' goes through a link.");
            }
        }

        return full;
    }

    /// <summary>Windows and macOS file systems are case-insensitive by default, so paths there compare ignoring case.</summary>
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool IsUnder(string full, string directory) =>
        full.StartsWith(directory + Path.DirectorySeparatorChar, PathComparison);

    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private string RequireRepository(Guid projectId)
    {
        if (!IsRepository(projectId))
        {
            throw new WorkingCopyException("The working copy has not been prepared.");
        }

        return PathFor(projectId);
    }

    private static void RequireBranchName(string branch)
    {
        if (!Domain.Projects.ProjectSettingsRules.IsValidBranchName(branch))
        {
            throw new WorkingCopyException("The branch name is not a valid Git branch name.");
        }
    }

    private async Task<GitCommandResult> RunAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken, bool allowFailure = false)
    {
        var result = _identities.TryGetValue(root, out var identity)
            ? await git.RunAsync(root, arguments, IdentityEnvironment(identity), cancellationToken)
            : await git.RunAsync(root, arguments, cancellationToken);
        if (!result.Succeeded && !allowFailure)
        {
            var error = result.StandardError.Trim();
            throw new GitCommandException($"git {arguments[0]} failed (exit {result.ExitCode}): {(error.Length > 500 ? error[..500] : error)}");
        }

        return result;
    }

    /// <summary>The author and committer of commits, merges and tags (git's identity variables win over <c>user.name</c>).</summary>
    private static Dictionary<string, string> IdentityEnvironment(GitCommitIdentity identity) => new(StringComparer.Ordinal)
    {
        ["GIT_AUTHOR_NAME"] = identity.Name,
        ["GIT_AUTHOR_EMAIL"] = identity.Email,
        ["GIT_COMMITTER_NAME"] = identity.Name,
        ["GIT_COMMITTER_EMAIL"] = identity.Email,
    };

    private static async Task<T> WithLockAsync<T>(Guid projectId, Func<Task<T>> action)
    {
        var gate = Locks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            return await action();
        }
        finally
        {
            gate.Release();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Initialised the local repository of project {ProjectId} on {DefaultBranch}")]
    private static partial void LogInitialised(ILogger logger, Guid projectId, string defaultBranch);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported a local repository with {TagCount} tags into the working copy of project {ProjectId}")]
    private static partial void LogImported(ILogger logger, Guid projectId, int tagCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cloned the repository of project {ProjectId} into its working copy")]
    private static partial void LogCloned(ILogger logger, Guid projectId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pushed branch {Branch} of project {ProjectId}")]
    private static partial void LogPushed(ILogger logger, Guid projectId, string branch);

    [LoggerMessage(Level = LogLevel.Information, Message = "Committed step {StepId} of project {ProjectId} as {Sha} on {Branch}")]
    private static partial void LogCommitted(ILogger logger, Guid projectId, Guid stepId, string sha, string branch);

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepId} of project {ProjectId} is already committed as {Sha}")]
    private static partial void LogAlreadyCommitted(ILogger logger, Guid projectId, Guid stepId, string sha);

    [LoggerMessage(Level = LogLevel.Information, Message = "Merged {Branch} into {DefaultBranch} for project {ProjectId} as {Sha}")]
    private static partial void LogMerged(ILogger logger, Guid projectId, string branch, string defaultBranch, string sha);

    [LoggerMessage(Level = LogLevel.Information, Message = "Merging the project branch of project {ProjectId} conflicts in {Count} files; the merge was aborted")]
    private static partial void LogMergeConflict(ILogger logger, Guid projectId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Tagged {Tag} on {Commit} for project {ProjectId}")]
    private static partial void LogTagged(ILogger logger, Guid projectId, string tag, string commit);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pushed tag {Tag} of project {ProjectId}")]
    private static partial void LogTagPushed(ILogger logger, Guid projectId, string tag);
}

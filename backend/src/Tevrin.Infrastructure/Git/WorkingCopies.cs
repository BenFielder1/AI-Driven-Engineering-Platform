using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Execution;

namespace Tevrin.Infrastructure.Git;

internal sealed partial class WorkingCopies(IWorkspaceStore workspaces, IGitCli git, ILogger<WorkingCopies> logger) : IWorkingCopies
{
    /// <summary>FR-326 (§4.77): the repository's rules file from 0.8.0, read first.</summary>
    public const string RulesPath = ".tevrin/rules.md";

    /// <summary>FR-326: the pre-0.8.0 rules file, read when the repository has no <see cref="RulesPath"/>.</summary>
    public const string LegacyRulesPath = ".aide/rules.md";
    public const string InitialCommitMessage = "Initial commit";

    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    /// <summary>FR-82: the commit identity per working-copy root (absent: Tevrin).</summary>
    private readonly ConcurrentDictionary<string, GitCommitIdentity> _identities = new(StringComparer.Ordinal);

    public void UseCommitIdentity(Guid projectId, GitCommitIdentity? identity)
    {
        var root = PathFor(projectId);
        if (identity is null)
        {
            _identities.TryRemove(root, out _);
        }
        else
        {
            _identities[root] = identity;
        }
    }

    public string PathFor(Guid projectId) => workspaces.PathFor(projectId);

    public bool IsRepository(Guid projectId) => Directory.Exists(Path.Combine(PathFor(projectId), ".git"));

    public async Task InitAsync(Guid projectId, string defaultBranch, CancellationToken cancellationToken)
    {
        RequireBranchName(defaultBranch);
        await WithLockAsync(projectId, async () =>
        {
            var path = PathFor(projectId);
            var dotGit = Path.Combine(path, ".git");
            if (File.Exists(dotGit) || (Directory.Exists(dotGit) && IsLink(new DirectoryInfo(dotGit))))
            {
                throw new WorkingCopyException("The working copy's .git is not a plain directory.");
            }

            Directory.CreateDirectory(path);
            if (!Directory.Exists(dotGit))
            {
                await RunAsync(path, ["init", "-q", "-b", defaultBranch], cancellationToken);
                LogInitialised(logger, projectId, defaultBranch);
            }

            if (await RefExistsAsync(path, defaultBranch, cancellationToken))
            {
                return 0;
            }

            // The empty initial commit belongs only on a repository that has no commit yet, with HEAD still the unborn
            // default branch (right after `git init`, or an init interrupted before its commit). An existing history
            // without the default branch is never patched with an empty commit on whatever is checked out.
            var hasCommits = (await RunAsync(path, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken, allowFailure: true)).Succeeded;
            var head = await RunAsync(path, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken, allowFailure: true);
            if (hasCommits || !head.Succeeded || head.StandardOutput.Trim() != $"refs/heads/{defaultBranch}")
            {
                throw new WorkingCopyException(
                    $"The working copy has history but no default branch '{defaultBranch}'. Create it, or correct the default branch in the project's Git settings.");
            }

            await RunAsync(path, ["commit", "-q", "--no-verify", "--allow-empty", "-m", InitialCommitMessage], cancellationToken);
            return 0;
        });
    }

    public async Task CheckoutBranchAsync(Guid projectId, string defaultBranch, string branch, CancellationToken cancellationToken)
    {
        RequireBranchName(defaultBranch);
        RequireBranchName(branch);
        await WithLockAsync(projectId, async () =>
        {
            await CheckoutCoreAsync(RequireRepository(projectId), defaultBranch, branch, cancellationToken);
            return 0;
        });
    }

    public async Task SyncFromRemoteAsync(Guid projectId, GitRemote remote, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(remote);
        await WithLockAsync(projectId, async () =>
        {
            var path = PathFor(projectId);
            var dotGit = Path.Combine(path, ".git");
            if (File.Exists(dotGit) || (Directory.Exists(dotGit) && IsLink(new DirectoryInfo(dotGit))))
            {
                throw new WorkingCopyException("The working copy's .git is not a plain directory.");
            }

            if (!Directory.Exists(dotGit))
            {
                if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
                {
                    throw new WorkingCopyException("The working copy folder holds files but no repository; an admin needs to remove it.");
                }

                Directory.CreateDirectory(workspaces.Root);
                await RunRemoteAsync(
                    workspaces.Root,
                    ["clone", "-q", "--no-tags", "--origin", GitRemote.Name, "--", remote.Url, projectId.ToString("D")],
                    remote,
                    cancellationToken);
                LogCloned(logger, projectId);
                return 0;
            }

            var current = await RunAsync(path, ["remote", "get-url", GitRemote.Name], cancellationToken, allowFailure: true);
            if (!current.Succeeded)
            {
                await RunAsync(path, ["remote", "add", GitRemote.Name, remote.Url], cancellationToken);
            }
            else if (current.StandardOutput.Trim() != remote.Url)
            {
                await RunAsync(path, ["remote", "set-url", GitRemote.Name, remote.Url], cancellationToken);
            }

            await RunRemoteAsync(path, ["fetch", "-q", "--no-tags", "--prune", GitRemote.Name], remote, cancellationToken);
            return 0;
        });
    }

    public async Task<ImportedRepository> ImportLocalAsync(Guid projectId, string sourcePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        return await WithLockAsync(projectId, async () =>
        {
            var source = Path.GetFullPath(sourcePath);
            var isWorkTree = Directory.Exists(Path.Combine(source, ".git"));
            var isBare = !isWorkTree && File.Exists(Path.Combine(source, "HEAD")) && Directory.Exists(Path.Combine(source, "objects"));
            if (!isWorkTree && !isBare)
            {
                throw new WorkingCopyException("The directory to import is not a Git repository.");
            }

            var path = PathFor(projectId);
            if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
            {
                throw new WorkingCopyException("The project's working copy already exists.");
            }

            Directory.CreateDirectory(workspaces.Root);
            var safeSource = source.Replace('\\', '/');
            await RunAsync(
                workspaces.Root,
                ["-c", "safe.directory=" + safeSource, "clone", "-q", "--no-hardlinks", "--origin", GitRemote.Name, "--", source, projectId.ToString("D")],
                cancellationToken);
            await RunAsync(path, ["remote", "remove", GitRemote.Name], cancellationToken);
            var branch = (await RunAsync(path, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true)).StandardOutput.Trim();
            var head = (await RunAsync(path, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], cancellationToken, allowFailure: true)).StandardOutput.Trim();
            if (branch.Length == 0 || head.Length == 0)
            {
                throw new WorkingCopyException("The repository to import has no commit on its default branch.");
            }

            var listed = await RunAsync(path, ["for-each-ref", "refs/tags", "--format=%(refname:strip=2)%09%(*objectname)%09%(objectname)"], cancellationToken);
            var tags = new List<ReleaseTagRef>();
            foreach (var line in listed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.TrimEnd('\r').Split('\t');
                if (parts.Length == 3 && parts[0].Length > 0)
                {
                    tags.Add(new ReleaseTagRef(parts[0], parts[1].Length > 0 ? parts[1] : parts[2]));
                }
            }

            LogImported(logger, projectId, tags.Count);
            return new ImportedRepository(branch, head, tags);
        });
    }

    public async Task CheckoutRemoteBranchAsync(Guid projectId, string defaultBranch, string branch, CancellationToken cancellationToken)
    {
        RequireBranchName(defaultBranch);
        RequireBranchName(branch);
        await WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            if (!await RefExistsAsync(root, branch, cancellationToken))
            {
                var remoteBranch = $"refs/remotes/{GitRemote.Name}/{branch}";
                var remoteDefault = $"refs/remotes/{GitRemote.Name}/{defaultBranch}";
                string start;
                if (await RefExistsAsync(root, remoteBranch, cancellationToken, qualified: true))
                {
                    start = remoteBranch;
                }
                else if (await RefExistsAsync(root, remoteDefault, cancellationToken, qualified: true))
                {
                    start = remoteDefault;
                }
                else
                {
                    throw new WorkingCopyException(
                        $"The default branch '{defaultBranch}' doesn't exist in the repository. Push an initial commit to it, or correct the default branch in the project's Git settings.");
                }

                await RunAsync(root, ["branch", "--no-track", branch, start], cancellationToken);
            }

            await DiscardLeftoversAsync(root, cancellationToken);
            var head = await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
            if (!head.Succeeded || head.StandardOutput.Trim() != branch)
            {
                await RunAsync(root, ["checkout", "-q", branch, "--"], cancellationToken);
            }

            return 0;
        });
    }

    public Task<GitCommandResult> PushBranchAsync(Guid projectId, string branch, GitRemote remote, CancellationToken cancellationToken)
    {
        RequireBranchName(branch);
        ArgumentNullException.ThrowIfNull(remote);
        return WithLockAsync(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var result = await git.RunAsync(
                root,
                ["push", "--porcelain", "--no-verify", GitRemote.Name, $"refs/heads/{branch}:refs/heads/{branch}"],
                remote.ConfigEnvironment,
                cancellationToken);
            if (result.Succeeded)
            {
                LogPushed(logger, projectId, branch);
            }

            return result with { StandardError = remote.Redact(result.StandardError), StandardOutput = remote.Redact(result.StandardOutput) };
        });
    }

    public Task<BranchComparison?> CompareAsync(Guid projectId, string baseRef, string branch, int maxCommits, int maxFiles, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseRef);
        RequireBranchName(branch);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<BranchComparison?>(null);
        }

        return WithLockAsync<BranchComparison?>(projectId, async () =>
        {
            var root = PathFor(projectId);
            var head = await RunAsync(root, ["rev-parse", "--verify", "--quiet", $"refs/heads/{branch}^{{commit}}"], cancellationToken, allowFailure: true);
            var start = await RunAsync(root, ["rev-parse", "--verify", "--quiet", $"{baseRef}^{{commit}}"], cancellationToken, allowFailure: true);
            if (!head.Succeeded || !start.Succeeded)
            {
                return null;
            }

            var headSha = head.StandardOutput.Trim();
            var baseSha = start.StandardOutput.Trim();
            var log = await RunAsync(
                root,
                ["log", "-z", "--format=%H%x1f%s", $"--max-count={maxCommits + 1}", $"{baseSha}..{headSha}", "--"],
                cancellationToken);
            var commits = log.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => entry.Trim('\n').Split('\u001f', 2))
                .Where(parts => parts.Length == 2)
                .Select(parts => new ComparedCommit(parts[0], parts[1]))
                .ToList();

            var diff = await RunAsync(root, ["diff", "--name-status", "-z", "--no-renames", $"{baseSha}...{headSha}", "--"], cancellationToken);
            var fields = diff.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            var files = new List<ComparedFile>();
            for (var i = 0; i + 1 < fields.Length; i += 2)
            {
                files.Add(new ComparedFile(fields[i + 1], FileStatus(fields[i])));
            }

            var truncated = commits.Count > maxCommits || files.Count > maxFiles;
            return new BranchComparison(baseSha, headSha, [.. commits.Take(maxCommits)], [.. files.Take(maxFiles)], truncated);
        });
    }

    private static string FileStatus(string code) => code.Length == 0 ? "changed" : code[0] switch
    {
        'A' => "added",
        'M' => "modified",
        'D' => "deleted",
        'R' => "renamed",
        'C' => "copied",
        _ => "changed",
    };

    /// <summary>A command that talks to the remote; git's error text is redacted before it can reach an exception or a log.</summary>
    private async Task RunRemoteAsync(string directory, IReadOnlyList<string> arguments, GitRemote remote, CancellationToken cancellationToken)
    {
        var result = await git.RunAsync(directory, arguments, remote.ConfigEnvironment, cancellationToken);
        if (!result.Succeeded)
        {
            var error = remote.Redact(result.StandardError.Trim());
            throw new GitCommandException($"git {arguments[0]} failed (exit {result.ExitCode}): {(error.Length > 500 ? error[..500] : error)}");
        }
    }

    public Task<IReadOnlyList<Domain.Review.RepositoryFile>?> ListFilesAsync(Guid projectId, string branch, int maxEntries, CancellationToken cancellationToken)
    {
        RequireBranchName(branch);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<IReadOnlyList<Domain.Review.RepositoryFile>?>(null);
        }

        return WithLockAsync<IReadOnlyList<Domain.Review.RepositoryFile>?>(projectId, async () =>
        {
            var root = PathFor(projectId);
            if (!await RefExistsAsync(root, branch, cancellationToken))
            {
                return null;
            }

            var listing = await RunAsync(root, ["ls-tree", "-r", "-z", "--long", "--full-tree", $"refs/heads/{branch}"], cancellationToken);
            var files = new List<Domain.Review.RepositoryFile>();
            foreach (var entry in listing.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                // "<mode> <type> <object> <size>\t<path>"
                var tab = entry.IndexOf('\t', StringComparison.Ordinal);
                if (tab < 0)
                {
                    continue;
                }

                var meta = entry[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var path = entry[(tab + 1)..];
                if (meta.Length < 4 || meta[1] != "blob" || !long.TryParse(meta[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var size)
                    || PathRules.IsUnsafe(PathRules.Normalize(path)))
                {
                    continue;
                }

                files.Add(new Domain.Review.RepositoryFile(path, size));
                if (files.Count >= maxEntries)
                {
                    break;
                }
            }

            return files;
        });
    }

    public Task<IReadOnlyList<string>?> ListPathsAtCommitAsync(Guid projectId, string commit, int maxEntries, CancellationToken cancellationToken)
    {
        RequireRevision(commit);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<IReadOnlyList<string>?>(null);
        }

        return WithLockAsync<IReadOnlyList<string>?>(projectId, async () =>
        {
            var root = PathFor(projectId);
            if (await ResolveCoreAsync(root, commit, cancellationToken) is not { } resolved)
            {
                return null;
            }

            var listing = await RunAsync(root, ["ls-tree", "-r", "-z", "--name-only", "--full-tree", resolved], cancellationToken);
            return
            [
                .. listing.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                    .Where(p => !PathRules.IsUnsafe(PathRules.Normalize(p)))
                    .Take(maxEntries),
            ];
        });
    }

    public Task<IReadOnlyDictionary<string, string>> ReadTextAtCommitAsync(Guid projectId, string commit, IReadOnlyList<string> paths, long maxBytes, CancellationToken cancellationToken)
    {
        RequireRevision(commit);
        ArgumentNullException.ThrowIfNull(paths);
        if (!IsRepository(projectId))
        {
            return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(StringComparer.Ordinal));
        }

        return WithLockAsync<IReadOnlyDictionary<string, string>>(projectId, async () =>
        {
            var root = PathFor(projectId);
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            if (await ResolveCoreAsync(root, commit, cancellationToken) is not { } resolved)
            {
                return files;
            }

            foreach (var path in paths.Distinct(StringComparer.Ordinal))
            {
                if (PathRules.IsUnsafe(PathRules.Normalize(path)))
                {
                    continue;
                }

                // The size first, so a huge file is never read into memory.
                var size = await RunAsync(root, ["cat-file", "-s", $"{resolved}:{path}"], cancellationToken, allowFailure: true);
                if (!size.Succeeded || !long.TryParse(size.StandardOutput.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var bytes) || bytes > maxBytes)
                {
                    continue;
                }

                var shown = await RunAsync(root, ["cat-file", "blob", $"{resolved}:{path}"], cancellationToken, allowFailure: true);
                if (shown.Succeeded && shown.StandardOutput.IndexOf('\0', StringComparison.Ordinal) < 0)
                {
                    files[path] = shown.StandardOutput;
                }
            }

            return files;
        });
    }

    public Task<IReadOnlyList<Domain.Review.SourceFile>> ReadCommittedAsync(Guid projectId, string branch, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        RequireBranchName(branch);
        ArgumentNullException.ThrowIfNull(paths);
        return WithLockAsync<IReadOnlyList<Domain.Review.SourceFile>>(projectId, async () =>
        {
            var root = RequireRepository(projectId);
            var files = new List<Domain.Review.SourceFile>();
            foreach (var path in paths.Distinct(StringComparer.Ordinal))
            {
                if (PathRules.IsUnsafe(PathRules.Normalize(path)))
                {
                    continue;
                }

                var shown = await RunAsync(root, ["cat-file", "blob", $"refs/heads/{branch}:{path}"], cancellationToken, allowFailure: true);
                if (shown.Succeeded && shown.StandardOutput.IndexOf('\0', StringComparison.Ordinal) < 0)
                {
                    files.Add(new Domain.Review.SourceFile(path, shown.StandardOutput));
                }
            }

            return files;
        });
    }

    public async Task<IReadOnlyList<WorkingFileContent>> ReadAsync(Guid projectId, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var root = PathFor(projectId);
        var result = new List<WorkingFileContent>();
        foreach (var path in paths.Select(PathRules.Normalize).Distinct(StringComparer.Ordinal))
        {
            result.Add(await ReadOneAsync(root, path, cancellationToken));
        }

        return result;
    }

    /// <summary>Under the lock: another step's join may be rewriting the working copy (FR-637).</summary>
    public Task<string?> ReadRulesAsync(Guid projectId, CancellationToken cancellationToken) =>
        WithLockAsync<string?>(projectId, async () =>
        {
            foreach (var path in new[] { RulesPath, LegacyRulesPath })
            {
                var file = await ReadOneAsync(PathFor(projectId), path, cancellationToken, allowProtected: true);
                if (file.State == WorkingFileState.Present)
                {
                    return file.Content;
                }
            }

            return null;
        });
}

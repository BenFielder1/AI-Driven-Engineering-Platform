namespace Tevrin.Infrastructure.Git;

/// <summary>
/// Who commits and tags in a working copy (author and committer). The default is Tevrin (<see cref="GitCli.AuthorName"/>);
/// FR-82: GitHub App projects commit as the App bot (<c>&lt;slug&gt;[bot]</c> with its noreply email).
/// </summary>
public sealed record GitCommitIdentity(string Name, string Email);

/// <summary>A file as committed: its repository path and content.</summary>
public sealed record CommittedFile(string Path, string Content);

/// <summary>A step's commit (FR-34): its SHA, whether it already existed (a redelivery), and the files it holds.</summary>
public sealed record StepCommitResult(string Sha, bool AlreadyCommitted, IReadOnlyList<CommittedFile> Files)
{
    /// <summary>FR-630: the files the step removed.</summary>
    public IReadOnlyList<string> DeletedPaths { get; init; } = [];

    /// <summary>Every file of the commit as the step's output, removals included.</summary>
    public IReadOnlyList<Domain.Execution.ProducedFile> ToProducedFiles() =>
    [
        .. Files.Select(f => new Domain.Execution.ProducedFile(f.Path, f.Content)),
        .. DeletedPaths.Select(Domain.Execution.ProducedFile.Deletion),
    ];
}

/// <summary>
/// A remote repository and how to reach it (FR-35): the clean URL (never holding credentials) and the per-command git
/// configuration (auth header, protocol allow-list) passed through the environment. <see cref="ToString"/> never shows the
/// configuration, and <see cref="Redact"/> removes the secrets from any text.
/// </summary>
public sealed class GitRemote
{
    public const string Name = "origin";

    private readonly IReadOnlyList<string> _secrets;

    public GitRemote(string url, IReadOnlyDictionary<string, string> configEnvironment, IEnumerable<string> secrets)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        ArgumentNullException.ThrowIfNull(configEnvironment);
        ArgumentNullException.ThrowIfNull(secrets);
        Url = url;
        ConfigEnvironment = configEnvironment;
        _secrets = [.. secrets.Where(v => !string.IsNullOrEmpty(v)).OrderByDescending(v => v.Length)];
    }

    public string Url { get; }

    public IReadOnlyDictionary<string, string> ConfigEnvironment { get; }

    /// <summary><paramref name="text"/> with every secret replaced by <c>***</c>.</summary>
    public string Redact(string? text)
    {
        var result = text ?? string.Empty;
        foreach (var secret in _secrets)
        {
            result = result.Replace(secret, "***", StringComparison.Ordinal);
        }

        return result;
    }

    public override string ToString() => Url;
}

/// <summary>A commit between the default branch and the project branch.</summary>
public sealed record ComparedCommit(string Sha, string Subject);

/// <summary>A file changed between the default branch and the project branch; <see cref="Status"/> is added, modified, deleted, renamed, copied or changed.</summary>
public sealed record ComparedFile(string Path, string Status);

/// <summary>FR-35 (Local "PR"): the project branch compared with the default branch (<c>base...head</c>).</summary>
public sealed record BranchComparison(string BaseSha, string HeadSha, IReadOnlyList<ComparedCommit> Commits, IReadOnlyList<ComparedFile> Files, bool Truncated);

/// <summary>
/// FR-42, FR-43: the outcome of merging the project branch into the default branch: merged (the default branch's new head,
/// which may be its old head when the branch was already merged), or not merged because of <see cref="Conflicts"/>.
/// </summary>
public sealed record MergeResult(bool Merged, string? Sha, IReadOnlyList<string> Conflicts)
{
    public static MergeResult Success(string sha) => new(true, sha, []);

    public static MergeResult Conflicted(IReadOnlyList<string> conflicts) => new(false, null, conflicts);
}

/// <summary>A release tag (FR-42) and the commit it points at (peeled).</summary>
public sealed record ReleaseTagRef(string Tag, string Commit);

/// <summary>
/// FR-73 (Local import): the repository copied into a project's working copy: its checked-out default branch, that branch's
/// head commit and every tag with its (peeled) commit.
/// </summary>
public sealed record ImportedRepository(string DefaultBranch, string HeadSha, IReadOnlyList<ReleaseTagRef> Tags);

/// <summary>A release tag looked up on a remote (FR-64), or the failed command.</summary>
public sealed record RemoteReleaseTags(bool Ok, IReadOnlyList<ReleaseTagRef> Tags, GitCommandResult? Failure);

/// <summary>A working copy can't be used safely (e.g. a path resolves outside it or through a link).</summary>
public sealed class WorkingCopyException : Exception
{
    public WorkingCopyException()
    {
    }

    public WorkingCopyException(string message)
        : base(message)
    {
    }

    public WorkingCopyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

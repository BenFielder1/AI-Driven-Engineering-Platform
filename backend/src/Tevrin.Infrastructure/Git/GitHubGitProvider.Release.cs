using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tevrin.Domain.Common;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Releases;

namespace Tevrin.Infrastructure.Git;

internal sealed partial class GitHubGitProvider
{
    /// <summary>
    /// FR-42 amended by FR-64, FR-43: reads the version's PR; the release tag already on GitHub that contains the branch (or
    /// the PR's merge) is a no-op; the tag on another commit fails the release with <c>TAG_EXISTS</c> before anything is
    /// merged (tags are never moved). Otherwise merges the PR through the API (<c>GitHub:ReleaseMergeMethod</c>,
    /// pinned to the fetched branch head, which must be the PR head GitHub reports), fetches the merge commit, tags it (annotated) in the working copy and pushes the
    /// tag with the token in the per-command header. A PR GitHub can't merge because of conflicts is listed with a trial
    /// merge in the working copy (<c>MERGE_CONFLICT</c>). The working copy was fetched by the caller's prepare.
    /// </summary>
    public async Task<ReleaseOutcome> ReleaseAsync(GitConnectionSettings settings, ReleaseRequest request, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(request);
        if (Remote(settings, token) is not { } remote || !ProjectSettingsRules.TryParseGitHubRepo(settings.RepoUrl, out var repo))
        {
            var missing = MissingRemote(settings, token);
            return ReleaseOutcome.Failed(ErrorCodes.GitError, missing.Reason!, missing.Transient);
        }

        if (request.PullRequestNumber is not { } number)
        {
            return ReleaseOutcome.Failed(
                ErrorCodes.GitError,
                "No pull request is recorded for the project branch, so there is nothing to merge. Open it again from the project's Git section, then retry the release.",
                transient: false);
        }

        var id = settings.ProjectId;
        try
        {
            var remoteHead = $"refs/remotes/{GitRemote.Name}/{request.Branch}";
            var head = await workingCopies.ResolveCommitAsync(id, remoteHead, cancellationToken)
                ?? await workingCopies.ResolveCommitAsync(id, $"refs/heads/{request.Branch}", cancellationToken);
            if (head is null)
            {
                return ReleaseOutcome.Failed(ErrorCodes.GitError, $"The project branch '{request.Branch}' doesn't exist in {repo.Owner}/{repo.Name}.", transient: false);
            }

            var client = clients.CreateClient(HttpClientName);
            var pull = $"repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Name)}/pulls/{number.ToString(CultureInfo.InvariantCulture)}";
            var pr = await ReadPullAsync(client, pull, token!, cancellationToken);
            if (pr.Failure is { } unreadable)
            {
                return unreadable;
            }

            var listed = await workingCopies.RemoteTagAsync(id, request.Tag, remote, cancellationToken);
            if (!listed.Ok)
            {
                var reason = Scrub(remote, id, $"Reading the release tag {request.Tag} failed: {listed.Failure!.StandardError.Trim()}");
                LogGitFailed(logger, id, "ls-remote", reason);
                return ReleaseOutcome.Failed(ErrorCodes.GitError, reason, GitHubFailures.IsTransientGitError(reason));
            }

            // FR-64: a tag pointing at the PR's merge commit is the release already made (reused); a tag anywhere else — even
            // a later commit that contains the merge — is TAG_EXISTS before anything is merged or recorded (tags never move).
            // ls-remote may list an annotated tag's object rather than its commit: peel it in the working copy (it was fetched).
            ExistingReleaseTag? existing = null;
            string? taggedCommit = null;
            if (listed.Tags.Count > 0 && listed.Tags[0] is { } found)
            {
                taggedCommit = await workingCopies.ResolveCommitAsync(id, found.Commit, cancellationToken) ?? found.Commit;
                var atMerge = pr.Merged && pr.MergeCommitSha is { } prMerge && IsCommitId(prMerge) && taggedCommit == prMerge;
                existing = new ExistingReleaseTag(found.Tag, atMerge);
            }

            var decision = ReleaseRules.DecideTag(request.Tag, existing);
            if (decision.IsFailure)
            {
                return ReleaseOutcome.Failed(decision.Error!.Code, decision.Error.Message, transient: false);
            }

            if (decision.Value)
            {
                return ReleaseOutcome.Released(taggedCommit!, request.Tag, alreadyTagged: true);
            }

            var tagName = request.Tag;
            string mergeSha;
            var mergedExternally = false;
            if (pr.Merged)
            {
                if (pr.MergeCommitSha is not { } merged || !IsCommitId(merged))
                {
                    return ReleaseOutcome.Failed(ErrorCodes.GitError, $"GitHub reports pull request #{number} as merged but returned no merge commit.", transient: true);
                }

                mergeSha = merged;
                mergedExternally = !string.Equals(request.RecordedMergeCommitSha, merged, StringComparison.Ordinal);
            }
            else
            {
                if (pr.State == "closed")
                {
                    return ReleaseOutcome.Failed(
                        ErrorCodes.PrClosed, $"Pull request #{number} was closed without merging. Reopen it on GitHub, then retry the release.", transient: false);
                }

                // FR-65: a draft PR can't be merged or reviewed: mark it ready for review (both strategies).
                if (pr.Draft && pr.NodeId is { Length: > 0 } nodeId)
                {
                    var marked = await api.MarkReadyForReviewAsync(token!, nodeId, cancellationToken);
                    LogMarkedReady(logger, id, number, marked);
                }

                if (!request.Merge)
                {
                    return ReleaseOutcome.Awaiting(
                        $"The merge strategy is manual: Tevrin never merges. Pull request #{number} is ready for review; merge it on GitHub.", refused: false);
                }

                if (pr.Mergeable == false)
                {
                    return await ConflictAsync(settings, request, head, cancellationToken)
                        ?? ReleaseOutcome.Failed(ErrorCodes.GitError, $"GitHub can't merge pull request #{number} (mergeable: false).", transient: false);
                }

                // The merge is pinned to the head the tag check above used: if GitHub's PR head differs (the branch moved, or
                // the fetch is behind), merging would release commits nobody checked. The next attempt fetches again.
                if (pr.HeadSha != head)
                {
                    return ReleaseOutcome.Failed(
                        ErrorCodes.GitError,
                        $"Pull request #{number} points at a different commit than the fetched project branch ({head[..12]}); the release retries with a fresh fetch.",
                        transient: true);
                }

                // §4.21: only the commit the production migrations ran on is merged (the merge call pins it).
                if (request.HeadMovedSinceMigrations(head) is { } moved)
                {
                    return moved;
                }

                var merge = await MergePullAsync(client, pull, number, ReleaseRules.MergeTitle(request.ProjectName, tagName), request.CoAuthorLine, head, token!, cancellationToken);
                if (merge.Sha is not { } sha)
                {
                    if (merge.NotMergeable)
                    {
                        // FR-65: refused without conflicts (branch protection, reviews, checks): a merge on GitHub is needed.
                        return await ConflictAsync(settings, request, head, cancellationToken)
                            ?? ReleaseOutcome.Awaiting(merge.Failure!.Reason!, refused: true);
                    }

                    if (merge.Refused)
                    {
                        return ReleaseOutcome.Awaiting(merge.Failure!.Reason!, refused: true);
                    }

                    return merge.Failure!;
                }

                mergeSha = sha;
                LogMerged(logger, id, number, sha);
            }

            if (request.OnMerged is { } onMerged)
            {
                await onMerged(mergeSha, cancellationToken);
            }

            // The merge commit is on GitHub: fetch it, tag it in the working copy, push the tag.
            await workingCopies.SyncFromRemoteAsync(id, remote, cancellationToken);
            if (await workingCopies.ResolveCommitAsync(id, mergeSha, cancellationToken) is null)
            {
                return ReleaseOutcome.Failed(ErrorCodes.GitError, $"The merge commit {mergeSha[..12]} isn't visible in the repository yet.", transient: true);
            }

            await workingCopies.CreateTagAsync(id, tagName, mergeSha, request.TagMessageFor(tagName), cancellationToken);
            var pushed = await workingCopies.PushTagAsync(id, tagName, remote, cancellationToken);
            if (!pushed.Succeeded)
            {
                var reason = Scrub(remote, id, $"git push of tag {tagName} failed (exit {pushed.ExitCode}): {pushed.StandardError.Trim()}");
                LogGitFailed(logger, id, "push tag", reason);

                // A tag pushed meanwhile ("already exists") is checked by the next attempt; other rejections are permanent.
                var transient = reason.Contains("already exists", StringComparison.OrdinalIgnoreCase) || GitHubFailures.IsTransientGitError(reason);
                return ReleaseOutcome.Failed(ErrorCodes.GitError, reason, transient);
            }

            return ReleaseOutcome.Released(mergeSha, tagName, alreadyTagged: false) with { MergedExternally = mergedExternally, MergedHead = pr.Merged ? pr.HeadSha : null };
        }
        catch (GitCommandException ex)
        {
            var reason = Scrub(remote, id, ex.Message);
            LogGitFailed(logger, id, "release", reason);
            return ReleaseOutcome.Failed(ErrorCodes.GitError, reason, GitHubFailures.IsTransientGitError(reason));
        }
        catch (WorkingCopyException ex)
        {
            return ReleaseOutcome.Failed(ErrorCodes.GitError, Scrub(remote, id, ex.Message), transient: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogGitFailed(logger, id, "release", ex.GetType().Name);
            return ReleaseOutcome.Failed(ErrorCodes.GitError, "The working copy could not be written on the Tevrin server. Ask an admin to check the server log.", transient: true);
        }
    }

    /// <summary>FR-61: looks the tag up through the API (<c>GET /repos/{owner}/{repo}/git/ref/tags/{tag}</c>; 404 = no such tag).</summary>
    public async Task<TagLookup> FindTagAsync(GitConnectionSettings settings, string tag, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrEmpty(tag);
        if (!ProjectSettingsRules.TryParseGitHubRepo(settings.RepoUrl, out var repo))
        {
            return TagLookup.Failed("The repository URL isn't a GitHub repository URL (https://github.com/owner/repo).", transient: false);
        }

        var refPath = string.Join('/', tag.Split('/').Select(Uri.EscapeDataString));
        var client = clients.CreateClient(HttpClientName);
        using var sent = await SendAsync(client, $"repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Name)}/git/ref/tags/{refPath}", token, cancellationToken);
        if (sent.Error is { } unreachable)
        {
            return TagLookup.Failed(unreachable, transient: true);
        }

        var response = sent.Message!;
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return TagLookup.Missing;
        }

        if (!response.IsSuccessStatusCode)
        {
            return TagLookup.Failed(await DescribeFailureAsync(response, cancellationToken), GitHubFailures.IsTransientStatus(response.StatusCode, IsRateLimited(response)));
        }

        // Only an object naming exactly this ref is the tag (older API versions answered prefix matches with an array).
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("ref", out var found)
                && found.ValueKind == JsonValueKind.String
                && found.GetString() == $"refs/tags/{tag}"
                ? TagLookup.Found
                : TagLookup.Missing;
        }
        catch (JsonException)
        {
            return TagLookup.Failed("GitHub returned an unreadable tag reference.", transient: true);
        }
    }

    /// <summary>FR-43: the conflicting files from a trial merge of the remote project branch into the remote default branch; <c>null</c> when it merges cleanly.</summary>
    private async Task<ReleaseOutcome?> ConflictAsync(GitConnectionSettings settings, ReleaseRequest request, string head, CancellationToken cancellationToken)
    {
        var files = await workingCopies.TrialMergeConflictsAsync(settings.ProjectId, ComparisonBaseRef(settings), head, cancellationToken);
        return files.Count == 0
            ? null
            : ReleaseOutcome.Conflicted(
                files,
                $"The pull request from {request.Branch} conflicts with {settings.DefaultBranch} in {files.Count} file(s). Resolve them on the project branch, then retry the release.");
    }

    private static async Task<PullState> ReadPullAsync(HttpClient client, string pull, string token, CancellationToken cancellationToken)
    {
        using var sent = await SendAsync(client, HttpMethod.Get, pull, token, cancellationToken);
        if (sent.Error is { } unreachable)
        {
            return PullState.Failed(ReleaseOutcome.Failed(ErrorCodes.GitError, unreachable, transient: true));
        }

        var response = sent.Message!;
        if (!response.IsSuccessStatusCode)
        {
            var reason = await DescribeFailureAsync(response, cancellationToken);
            return PullState.Failed(ReleaseOutcome.Failed(ErrorCodes.GitError, reason, GitHubFailures.IsTransientStatus(response.StatusCode, IsRateLimited(response))));
        }

        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return PullState.Failed(ReleaseOutcome.Failed(ErrorCodes.GitError, "GitHub returned an unreadable pull request.", transient: true));
            }

            return new PullState(
                Text(root, "state"),
                root.TryGetProperty("merged", out var merged) && merged.ValueKind == JsonValueKind.True,
                root.TryGetProperty("mergeable", out var mergeable) && mergeable.ValueKind is JsonValueKind.True or JsonValueKind.False ? mergeable.GetBoolean() : null,
                Text(root, "merge_commit_sha"),
                root.TryGetProperty("head", out var prHead) && prHead.ValueKind == JsonValueKind.Object ? Text(prHead, "sha") : null,
                null)
            {
                Draft = root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True,
                NodeId = Text(root, "node_id"),
            };
        }
        catch (JsonException)
        {
            return PullState.Failed(ReleaseOutcome.Failed(ErrorCodes.GitError, "GitHub returned an unreadable pull request.", transient: true));
        }
    }

    private async Task<MergeAttempt> MergePullAsync(
        HttpClient client, string pull, int number, string mergeTitle, string? coAuthorLine, string headSha, string token, CancellationToken cancellationToken)
    {
        // Pinned: GitHub refuses (409) if the branch moved since it was fetched; the job retries and fetches it again.
        var body = new Dictionary<string, string> { ["merge_method"] = options.Value.ReleaseMergeMethod, ["commit_title"] = mergeTitle, ["sha"] = headSha };

        // FR-174: the trailer is the merge commit's body, its last paragraph; without one GitHub keeps its default body.
        if (coAuthorLine is not null)
        {
            body["commit_message"] = coAuthorLine;
        }

        using var sent = await SendAsync(client, HttpMethod.Put, $"{pull}/merge", token, cancellationToken, JsonContent.Create(body));
        if (sent.Error is { } unreachable)
        {
            return new MergeAttempt(null, false, ReleaseOutcome.Failed(ErrorCodes.GitError, unreachable, transient: true));
        }

        var response = sent.Message!;
        if (response.IsSuccessStatusCode)
        {
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                if (json.RootElement.ValueKind == JsonValueKind.Object && Text(json.RootElement, "sha") is { } sha && IsCommitId(sha))
                {
                    return new MergeAttempt(sha, false, null);
                }
            }
            catch (JsonException)
            {
            }

            // Merged, but the reply is unreadable: the next attempt reads the PR as merged and uses its merge commit.
            return new MergeAttempt(null, false, ReleaseOutcome.Failed(ErrorCodes.GitError, $"GitHub merged pull request #{number} but returned an unreadable reply.", transient: true));
        }

        var reason = await DescribeFailureAsync(response, cancellationToken);
        LogMergeFailed(logger, number, (int)response.StatusCode);

        // §4.14: a rate-limited (or secondary rate-limited) 403 is not a refusal: the job waits for the reset and merges then.
        if (response.StatusCode == HttpStatusCode.Forbidden
            && (IsRateLimited(response) || reason.Contains("rate limit", StringComparison.OrdinalIgnoreCase)))
        {
            var now = TimeProvider.System.GetUtcNow();
            throw new GitHub.GitHubRateLimitedException(GitHub.GitHubApi.RateLimitResetAt(response, now) ?? now + TimeSpan.FromMinutes(1));
        }

        // 405: not mergeable (conflicts, or branch protection: required reviews/checks); 409: the head moved since it was
        // fetched (retry); 403/422: Tevrin may not merge (permission, merge method) — FR-65 awaits a merge on GitHub.
        return response.StatusCode switch
        {
            HttpStatusCode.MethodNotAllowed => new MergeAttempt(null, true, ReleaseOutcome.Failed(ErrorCodes.GitError, reason, transient: false)),
            HttpStatusCode.Conflict => new MergeAttempt(null, false, ReleaseOutcome.Failed(ErrorCodes.GitError, reason, transient: true)),
            HttpStatusCode.Forbidden or HttpStatusCode.UnprocessableEntity =>
                new MergeAttempt(null, false, ReleaseOutcome.Failed(ErrorCodes.GitError, reason, transient: false)) { Refused = true },
            _ => new MergeAttempt(null, false, ReleaseOutcome.Failed(ErrorCodes.GitError, reason, GitHubFailures.IsTransientStatus(response.StatusCode, IsRateLimited(response)))),
        };
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsCommitId(string value) => value.Length is 40 or 64 && value.All(char.IsAsciiHexDigitLower);

    /// <summary>The project PR as the release needs it, or the failure reading it.</summary>
    private sealed record PullState(string? State, bool Merged, bool? Mergeable, string? MergeCommitSha, string? HeadSha, ReleaseOutcome? Failure)
    {
        public bool Draft { get; init; }

        public string? NodeId { get; init; }

        public static PullState Failed(ReleaseOutcome failure) => new(null, false, null, null, null, failure);
    }

    /// <summary>
    /// The merge API's answer: the merge commit, or whether GitHub found the PR not mergeable (405), or refused the merge
    /// for missing permission or an invalid request (403 without a rate limit, 422) — FR-65 awaiting merge — or the failure.
    /// </summary>
    private sealed record MergeAttempt(string? Sha, bool NotMergeable, ReleaseOutcome? Failure)
    {
        public bool Refused { get; init; }
    }
}

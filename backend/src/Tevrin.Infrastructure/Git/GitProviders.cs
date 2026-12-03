using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;

namespace Tevrin.Infrastructure.Git;

/// <summary>
/// GitHub via its REST API (FR-10, FR-36), through the named HttpClient <see cref="HttpClientName"/> whose base address
/// is <c>GitHub:ApiBaseUrl</c> (default https://api.github.com/; set it for GitHub Enterprise or tests), and git over
/// HTTPS with the project token (FR-34, FR-35) through <see cref="GitHubRemotes"/>.
/// </summary>
internal sealed partial class GitHubGitProvider(
    IHttpClientFactory clients,
    IWorkingCopies workingCopies,
    IWorkspaceStore workspaces,
    IOptions<GitHubGitOptions> options,
    GitHub.GitHubApi api,
    ILogger<GitHubGitProvider> logger) : IGitProvider
{
    public const string HttpClientName = "github";
    public const string ApiBaseUrlKey = "GitHub:ApiBaseUrl";
    public const string DefaultApiBaseUrl = "https://api.github.com/";
    public const string ApiVersion = "2022-11-28";

    private const int MaxReasonLength = 300;

    public GitProvider Kind => GitProvider.GithubPat;

    public async Task<GitTestResult> TestConnectionAsync(GitConnectionSettings settings, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!ProjectSettingsRules.TryParseGitHubRepo(settings.RepoUrl, out var repo))
        {
            return GitTestResult.Failed("The repository URL isn't a GitHub repository URL (https://github.com/owner/repo).");
        }

        var client = clients.CreateClient(HttpClientName);
        var repoPath = $"repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Name)}";

        bool writable;
        using (var response = await SendAsync(client, repoPath, token, cancellationToken))
        {
            if (response.Error is { } unreachable)
            {
                return GitTestResult.Failed(unreachable);
            }

            if (!response.Message!.IsSuccessStatusCode)
            {
                var reason = await DescribeFailureAsync(response.Message, cancellationToken);
                LogTestFailed(logger, settings.ProjectId, (int)response.Message.StatusCode);
                return GitTestResult.Failed(reason);
            }

            writable = await CanPushAsync(response.Message, cancellationToken);
        }

        bool branchExists;
        var branchPath = $"{repoPath}/branches/{Uri.EscapeDataString(settings.DefaultBranch)}";
        using (var response = await SendAsync(client, branchPath, token, cancellationToken))
        {
            if (response.Error is { } unreachable)
            {
                return GitTestResult.Failed(unreachable, reachable: true, writable: writable);
            }

            if (response.Message!.StatusCode == HttpStatusCode.NotFound)
            {
                branchExists = false;
            }
            else if (!response.Message.IsSuccessStatusCode)
            {
                var reason = await DescribeFailureAsync(response.Message, cancellationToken);
                return GitTestResult.Failed(reason, reachable: true, writable: writable);
            }
            else
            {
                branchExists = true;
            }
        }

        string? failure = null;
        if (!writable)
        {
            failure = string.IsNullOrEmpty(token)
                ? "No access token is saved, so Tevrin can't push to the repository. Save a token with Contents: read and write."
                : "The token can't push to this repository. It needs Contents: read and write (or the repo scope).";
        }
        else if (!branchExists)
        {
            failure = $"The default branch '{settings.DefaultBranch}' doesn't exist in {repo.Owner}/{repo.Name}.";
        }

        LogTested(logger, settings.ProjectId, writable, branchExists);
        return new GitTestResult(failure is null, Reachable: true, writable, branchExists, failure);
    }

    /// <summary>
    /// FR-35: clones the repository over HTTPS with the project token into the working copy (or fetches when it is already
    /// there), then checks out the project branch, created from the remote project branch if an earlier run pushed it, else
    /// from the remote default branch.
    /// </summary>
    public async Task<GitOutcome> PrepareWorkingCopyAsync(GitConnectionSettings settings, string branchName, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Remote(settings, token) is not { } remote)
        {
            return MissingRemote(settings, token);
        }

        try
        {
            await workingCopies.SyncFromRemoteAsync(settings.ProjectId, remote, cancellationToken);
            await workingCopies.CheckoutRemoteBranchAsync(settings.ProjectId, settings.DefaultBranch, branchName, cancellationToken);
            return GitOutcome.Success;
        }
        catch (GitCommandException ex)
        {
            var reason = Scrub(remote, settings.ProjectId, ex.Message);
            LogGitFailed(logger, settings.ProjectId, "prepare", reason);
            return GitOutcome.Failed(reason, GitHubFailures.IsTransientGitError(reason));
        }
        catch (WorkingCopyException ex)
        {
            var reason = Scrub(remote, settings.ProjectId, ex.Message);
            LogGitFailed(logger, settings.ProjectId, "prepare", reason);
            return GitOutcome.Failed(reason, transient: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogGitFailed(logger, settings.ProjectId, "prepare", ex.GetType().Name);
            return GitOutcome.Failed("The working copy could not be written on the Tevrin server. Ask an admin to check the server log and the Workspaces:Root volume.");
        }
    }

    /// <summary>FR-34: pushes the project branch (fast-forward only) over HTTPS with the project token.</summary>
    public async Task<GitOutcome> PublishBranchAsync(GitConnectionSettings settings, string branchName, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Remote(settings, token) is not { } remote)
        {
            return MissingRemote(settings, token);
        }

        try
        {
            var result = await workingCopies.PushBranchAsync(settings.ProjectId, branchName, remote, cancellationToken);
            if (result.Succeeded)
            {
                return GitOutcome.Success;
            }

            var reason = Scrub(remote, settings.ProjectId, $"git push failed (exit {result.ExitCode}): {result.StandardError.Trim()}");
            LogGitFailed(logger, settings.ProjectId, "push", reason);
            return GitOutcome.Failed(reason, GitHubFailures.IsTransientGitError(reason));
        }
        catch (GitCommandException ex)
        {
            var reason = Scrub(remote, settings.ProjectId, ex.Message);
            LogGitFailed(logger, settings.ProjectId, "push", reason);
            return GitOutcome.Failed(reason, GitHubFailures.IsTransientGitError(reason));
        }
        catch (WorkingCopyException ex)
        {
            return GitOutcome.Failed(Scrub(remote, settings.ProjectId, ex.Message), transient: false);
        }
    }

    /// <summary>
    /// FR-36: reuses the open PR from the project branch to the default branch if there is one; otherwise creates it. A
    /// create that races another (422 "already exists") looks the PR up again, so exactly one PR exists.
    /// </summary>
    public async Task<PullRequestOutcome> OpenPullRequestAsync(GitConnectionSettings settings, PullRequestRequest request, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(request);
        if (!ProjectSettingsRules.TryParseGitHubRepo(settings.RepoUrl, out var repo))
        {
            return PullRequestOutcome.Failed("The repository URL isn't a GitHub repository URL (https://github.com/owner/repo).", transient: false);
        }

        if (string.IsNullOrEmpty(token))
        {
            return PullRequestOutcome.Failed("No access token is saved, so Tevrin can't open the pull request. Save a token with Contents and Pull requests: read and write.", transient: false);
        }

        var client = clients.CreateClient(HttpClientName);
        var pulls = $"repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Name)}/pulls";
        var existing = await FindOpenPullRequestAsync(client, pulls, repo.Owner, request.HeadBranch, settings.DefaultBranch, token, cancellationToken);
        if (existing is not null)
        {
            if (!existing.Ok)
            {
                return existing;
            }

            LogPullRequestReused(logger, settings.ProjectId, existing.Number);
            return await UpdatePullRequestAsync(client, pulls, existing, request, settings.ProjectId, token, cancellationToken);
        }

        var body = new
        {
            title = request.Title,
            head = request.HeadBranch,
            @base = settings.DefaultBranch,
            body = request.Body,
            maintainer_can_modify = false,
        };
        using var sent = await SendAsync(client, HttpMethod.Post, pulls, token, cancellationToken, JsonContent.Create(body));
        if (sent.Error is { } unreachable)
        {
            return PullRequestOutcome.Failed(unreachable, transient: true);
        }

        var response = sent.Message!;
        if (response.StatusCode == HttpStatusCode.Created)
        {
            var created = await ReadPullRequestAsync(response, cancellationToken);
            LogPullRequestOpened(logger, settings.ProjectId, created.Number);
            return created;
        }

        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            // Another create won the race (or GitHub already has one): use it. Anything else is GitHub's validation message.
            var raced = await FindOpenPullRequestAsync(client, pulls, repo.Owner, request.HeadBranch, settings.DefaultBranch, token, cancellationToken);
            if (raced is not null)
            {
                return raced;
            }
        }

        var reason = await DescribeFailureAsync(response, cancellationToken);
        LogPullRequestFailed(logger, settings.ProjectId, (int)response.StatusCode);
        return PullRequestOutcome.Failed(reason, GitHubFailures.IsTransientStatus(response.StatusCode, IsRateLimited(response)));
    }

    public string ComparisonBaseRef(GitConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return $"refs/remotes/{GitRemote.Name}/{settings.DefaultBranch}";
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Projects;

namespace Tevrin.Infrastructure.Git;

internal sealed partial class GitHubGitProvider
{
    /// <summary>
    /// Brings a reused open PR's title and description up to date (they describe the plan that just completed). A transient
    /// failure retries the job; a permanent one (e.g. the token may not edit it) keeps the PR as it is.
    /// </summary>
    private async Task<PullRequestOutcome> UpdatePullRequestAsync(
        HttpClient client, string pulls, PullRequestOutcome reused, PullRequestRequest request, Guid projectId, string token, CancellationToken cancellationToken)
    {
        if (reused.Number is not { } number)
        {
            return reused;
        }

        var path = $"{pulls}/{number.ToString(CultureInfo.InvariantCulture)}";
        using var sent = await SendAsync(client, HttpMethod.Patch, path, token, cancellationToken, JsonContent.Create(new { title = request.Title, body = request.Body }));
        if (sent.Error is { } unreachable)
        {
            return PullRequestOutcome.Failed(unreachable, transient: true);
        }

        var response = sent.Message!;
        if (response.IsSuccessStatusCode)
        {
            return reused;
        }

        if (GitHubFailures.IsTransientStatus(response.StatusCode, IsRateLimited(response)))
        {
            return PullRequestOutcome.Failed(await DescribeFailureAsync(response, cancellationToken), transient: true);
        }

        LogPullRequestUpdateFailed(logger, projectId, number, (int)response.StatusCode);
        return reused;
    }

    /// <summary>The open PR for <paramref name="head"/> → <paramref name="defaultBranch"/>, a failure, or <c>null</c> when there is none.</summary>
    private static async Task<PullRequestOutcome?> FindOpenPullRequestAsync(
        HttpClient client, string pulls, string owner, string head, string defaultBranch, string token, CancellationToken cancellationToken)
    {
        var query = $"{pulls}?state=open&head={Uri.EscapeDataString($"{owner}:{head}")}&base={Uri.EscapeDataString(defaultBranch)}&per_page=1";
        using var sent = await SendAsync(client, HttpMethod.Get, query, token, cancellationToken);
        if (sent.Error is { } unreachable)
        {
            return PullRequestOutcome.Failed(unreachable, transient: true);
        }

        var response = sent.Message!;
        if (!response.IsSuccessStatusCode)
        {
            var reason = await DescribeFailureAsync(response, cancellationToken);
            return PullRequestOutcome.Failed(reason, GitHubFailures.IsTransientStatus(response.StatusCode, IsRateLimited(response)));
        }

        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() == 0)
            {
                return null;
            }

            var (number, url) = PullRequestFields(json.RootElement[0]);
            return PullRequestOutcome.Opened(number, url, reused: true);
        }
        catch (JsonException)
        {
            return PullRequestOutcome.Failed("GitHub returned an unreadable pull request list.", transient: true);
        }
    }

    private static async Task<PullRequestOutcome> ReadPullRequestAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var (number, url) = PullRequestFields(json.RootElement);
            return PullRequestOutcome.Opened(number, url, reused: false);
        }
        catch (JsonException)
        {
            // Created, but unreadable: the next attempt finds it as the open PR for the branch.
            return PullRequestOutcome.Failed("GitHub created the pull request but returned an unreadable reply.", transient: true);
        }
    }

    /// <summary>The PR number and its https web URL (anything else is dropped; at most 500 characters).</summary>
    private static (int? Number, string? Url) PullRequestFields(JsonElement pr)
    {
        if (pr.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        int? number = pr.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var value) ? value : null;
        string? url = pr.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String
            && Uri.TryCreate(u.GetString(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.OriginalString.Length <= 500
            ? uri.OriginalString
            : null;
        return (number, url);
    }

    private static bool IsRateLimited(HttpResponseMessage response) =>
        response.Headers.RetryAfter is not null
        || (response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.Any(v => v.Trim() == "0"));

    private GitRemote? Remote(GitConnectionSettings settings, string? token) =>
        !string.IsNullOrEmpty(token) && ProjectSettingsRules.TryParseGitHubRepo(settings.RepoUrl, out var repo)
            ? GitHubRemotes.Create(options.Value, repo, token)
            : null;

    private static GitOutcome MissingRemote(GitConnectionSettings settings, string? token) =>
        !ProjectSettingsRules.TryParseGitHubRepo(settings.RepoUrl, out _)
            ? GitOutcome.Failed("The repository URL isn't a GitHub repository URL (https://github.com/owner/repo).", transient: false)
            : GitOutcome.Failed(
                string.IsNullOrEmpty(token)
                    ? "No access token is saved, so Tevrin can't clone or push. Save a token with Contents and Pull requests: read and write."
                    : "The repository can't be reached.",
                transient: false);

    /// <summary>Removes the token (in any form) and the server's working-copy paths from text shown to users or logged.</summary>
    private string Scrub(GitRemote remote, Guid projectId, string text)
    {
        var cleaned = remote.Redact(text);
        foreach (var path in new[] { workspaces.PathFor(projectId), workspaces.Root })
        {
            cleaned = cleaned.Replace(path, "<working copy>", StringComparison.OrdinalIgnoreCase)
                .Replace(path.Replace('\\', '/'), "<working copy>", StringComparison.OrdinalIgnoreCase);
        }

        return Clean(cleaned);
    }

    private static Task<Sent> SendAsync(HttpClient client, string path, string? token, CancellationToken cancellationToken) =>
        SendAsync(client, HttpMethod.Get, path, token, cancellationToken);

    private static async Task<Sent> SendAsync(HttpClient client, HttpMethod method, string path, string? token, CancellationToken cancellationToken, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = content };
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            return new Sent(null, $"Could not reach GitHub: {Clean(ex.Message)}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Sent(null, "Could not reach GitHub: the request timed out.");
        }

        // §4.14, NFR-REL: a rate limit isn't a failure: request paths answer 429 GITHUB_RATE_LIMITED, jobs wait for the reset.
        if (GitHub.GitHubApi.RateLimitResetAt(response, TimeProvider.System.GetUtcNow()) is { } resetAt)
        {
            response.Dispose();
            throw new GitHub.GitHubRateLimitedException(resetAt);
        }

        return new Sent(response, null);
    }

    private static async Task<bool> CanPushAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return json.RootElement.TryGetProperty("permissions", out var permissions)
                && permissions.ValueKind == JsonValueKind.Object
                && permissions.TryGetProperty("push", out var push)
                && push.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>"GitHub: {message} (HTTP {status})" from GitHub's error body, plus a hint for the usual cases.</summary>
    private static async Task<string> DescribeFailureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? message = null;
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("message", out var m)
                && m.ValueKind == JsonValueKind.String)
            {
                message = Clean(m.GetString());
            }
        }
        catch (JsonException)
        {
        }

        var status = (int)response.StatusCode;
        var reason = $"GitHub: {message ?? response.ReasonPhrase ?? "request failed"} (HTTP {status})";
        var hint = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => " The token is invalid or expired.",
            HttpStatusCode.NotFound => " The repository doesn't exist, or the token can't access it.",
            HttpStatusCode.Forbidden => " The token lacks access, or the API rate limit was hit.",
            _ => string.Empty,
        };
        return reason + hint;
    }

    private static string Clean(string? text)
    {
        var cleaned = new string((text ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > MaxReasonLength ? cleaned[..MaxReasonLength] : cleaned;
    }

    private sealed record Sent(HttpResponseMessage? Message, string? Error) : IDisposable
    {
        public void Dispose() => Message?.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "GitHub connection test for project {ProjectId}: writable={Writable}, default branch exists={BranchExists}")]
    private static partial void LogTested(ILogger logger, Guid projectId, bool writable, bool branchExists);

    [LoggerMessage(Level = LogLevel.Information, Message = "GitHub connection test for project {ProjectId} failed with HTTP {Status}")]
    private static partial void LogTestFailed(ILogger logger, Guid projectId, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Git {Operation} for GitHub project {ProjectId} failed: {Reason}")]
    private static partial void LogGitFailed(ILogger logger, Guid projectId, string operation, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Opened pull request #{Number} for project {ProjectId}")]
    private static partial void LogPullRequestOpened(ILogger logger, Guid projectId, int? number);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reusing open pull request #{Number} for project {ProjectId}")]
    private static partial void LogPullRequestReused(ILogger logger, Guid projectId, int? number);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Updating the description of pull request #{Number} for project {ProjectId} failed with HTTP {Status}; it is reused as it is")]
    private static partial void LogPullRequestUpdateFailed(ILogger logger, Guid projectId, int number, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Opening the pull request for project {ProjectId} failed with HTTP {Status}")]
    private static partial void LogPullRequestFailed(ILogger logger, Guid projectId, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Merged pull request #{Number} for project {ProjectId} as {Sha}")]
    private static partial void LogMerged(ILogger logger, Guid projectId, int number, string sha);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Merging pull request #{Number} failed with HTTP {Status}")]
    private static partial void LogMergeFailed(ILogger logger, int number, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Draft pull request #{Number} of project {ProjectId} marked ready for review: {Marked}")]
    private static partial void LogMarkedReady(ILogger logger, Guid projectId, int number, bool marked);
}

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Logging;
using Tevrin.Domain.Common;

namespace Tevrin.Api.Errors;

/// <summary>Maps exceptions to ProblemDetails: optimistic-concurrency failures → 409 <c>CONFLICT</c>, a Build project with no
/// pipeline run (FR-614, FR-615) → 409 <c>INVALID_STATE</c>, malformed
/// requests → 400 <c>VALIDATION</c>, GitHub rate limits → 429 <c>GITHUB_RATE_LIMITED</c> with <c>Retry-After</c> (§4.14),
/// everything else → 500 without exception details.</summary>
public sealed partial class GlobalExceptionHandler(IProblemDetailsService problemDetails, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is Infrastructure.GitHub.GitHubRateLimitedException limited)
        {
            // §4.14: GitHub's rate limit for the token in use; Retry-After is the seconds until its reset.
            var now = httpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            ResponseDocs.SetRetryAfter(httpContext, TimeSpan.FromSeconds(Domain.GitHub.GitHubRules.RetryAfterSeconds(limited.ResetAt, now)));
        }

        if (exception is Infrastructure.GitLab.GitLabRateLimitedException gitLabLimited)
        {
            var now = httpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            ResponseDocs.SetRetryAfter(httpContext, TimeSpan.FromSeconds(Domain.GitHub.GitHubRules.RetryAfterSeconds(gitLabLimited.ResetAt, now)));
        }

        if (exception is Infrastructure.Bitbucket.BitbucketRateLimitedException bitbucketLimited)
        {
            var now = httpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            ResponseDocs.SetRetryAfter(httpContext, TimeSpan.FromSeconds(Domain.GitHub.GitHubRules.RetryAfterSeconds(bitbucketLimited.ResetAt, now)));
        }

        var (status, code, title) = exception switch
        {
            Infrastructure.GitLab.GitLabRateLimitedException => (StatusCodes.Status429TooManyRequests, ErrorCodes.UpstreamRateLimited,
                "GitLab is rate limiting requests. Try again after the time in Retry-After."),
            Infrastructure.Bitbucket.BitbucketRateLimitedException => (StatusCodes.Status429TooManyRequests, ErrorCodes.UpstreamRateLimited,
                "Bitbucket is rate limiting requests. Try again after the time in Retry-After."),
            Infrastructure.GitHub.GitHubRateLimitedException => (StatusCodes.Status429TooManyRequests, ErrorCodes.GitHubRateLimited,
                "GitHub's API rate limit is exhausted. Try again after the time in Retry-After."),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, ErrorCodes.Conflict,
                "The resource was changed by someone else. Reload and try again."),
            Infrastructure.Persistence.BuildRunMissingException => (StatusCodes.Status409Conflict, ErrorCodes.InvalidState,
                "This project has no pipeline run for its current version, so its lifecycle can't change. An administrator needs to restore it."),
            BadHttpRequestException bad => (bad.StatusCode, ApiProblems.DefaultCodeFor(bad.StatusCode), "The request is invalid."),
            _ => (StatusCodes.Status500InternalServerError, (string?)null, "An unexpected error occurred."),
        };

        var path = LogPaths.Redact(httpContext.Request.Path);
        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception, httpContext.Request.Method, path);
        }
        else
        {
            LogHandled(logger, exception, status, httpContext.Request.Method, path);
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title };
        if (code is not null)
        {
            problem.Extensions[ApiProblems.ErrorCodeKey] = code;
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Exception mapped to {Status} for {Method} {Path}")]
    private static partial void LogHandled(ILogger logger, Exception exception, int status, string method, string path);
}

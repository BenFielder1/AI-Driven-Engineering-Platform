using System.Globalization;
using Microsoft.Net.Http.Headers;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Hosting;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.ConsumerApi.Errors;

/// <summary>
/// FR-495, §6: the consumer API's errors are ProblemDetails with an <c>errorCode</c> from the spec's table (status from
/// <see cref="ErrorCodes.StatusCodeFor"/>); 401 and 403 carry RFC 6750's <c>WWW-Authenticate</c>, 429 <c>Retry-After</c>.
/// The <c>errorCode</c> of each answer is kept on the request for the request counter (<see cref="ConsumerTelemetry"/>).
/// </summary>
public static class ConsumerProblems
{
    /// <summary>The request item holding the <c>errorCode</c> of the answer.</summary>
    public const string ErrorCodeItem = "tevrin.consumer.errorCode";

    /// <summary>The extension with an error's details (<c>INPUT_INVALID</c>'s paths), as the API's problems name it.</summary>
    public const string DetailsKey = "details";

    /// <summary>FR-524: <c>SECRET_REQUIRED</c>'s secret names.</summary>
    public const string SecretsKey = "secrets";

    /// <summary>The reason extension (<c>QUOTA_EXCEEDED</c>'s quota: <c>activeRuns</c>, <c>dailyRuns</c> or <c>workspaces</c>).</summary>
    public const string ReasonKey = "reason";

    /// <summary>Field errors, as validation problems carry them.</summary>
    public const string ErrorsKey = "errors";

    /// <summary>The <c>errorCode</c> of a framework-produced error (routing 404, 405, a body over the cap), or none.</summary>
    public static string? DefaultCodeFor(int status) => status switch
    {
        StatusCodes.Status400BadRequest or StatusCodes.Status413PayloadTooLarge => ErrorCodes.Validation,
        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthenticated,
        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
        StatusCodes.Status404NotFound or StatusCodes.Status405MethodNotAllowed => ErrorCodes.NotFound,
        StatusCodes.Status409Conflict => ErrorCodes.Conflict,
        StatusCodes.Status429TooManyRequests => ErrorCodes.RateLimited,
        _ => null,
    };

    /// <summary>§4.111's refusal as a result: the ProblemDetails and the <c>WWW-Authenticate</c> header.</summary>
    public static IResult Refusal(ConsumerDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return new ChallengeResult(decision.WwwAuthenticate, Problem(decision.ErrorCode ?? ErrorCodes.NotFound, Detail(decision.ErrorCode)));
    }

    /// <summary>A ProblemDetails result for <paramref name="code"/>, its status from the error table.</summary>
    public static IResult Problem(string code, string detail)
    {
        ArgumentNullException.ThrowIfNull(code);
        var status = ErrorCodes.StatusCodeFor(code) ?? StatusCodes.Status500InternalServerError;
        return new CodedResult(code, TypedResults.Problem(
            statusCode: status,
            title: Title(code),
            detail: detail,
            extensions: new Dictionary<string, object?> { [ProblemKeys.ErrorCode] = code }));
    }

    /// <summary>
    /// A ProblemDetails result for a domain error, with what the error carries: <c>details</c> (e.g. <c>INPUT_INVALID</c>'s
    /// failing paths), <c>secrets</c> for <c>SECRET_REQUIRED</c> (the names to provide, FR-524), <c>reason</c> (the quota
    /// <c>QUOTA_EXCEEDED</c> names), <c>errors</c> for a field and, with a wait, <c>Retry-After</c> in whole seconds.
    /// </summary>
    public static IResult FromError(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var extensions = new Dictionary<string, object?> { [ProblemKeys.ErrorCode] = error.Code };
        if (error.Details.Count > 0)
        {
            extensions[DetailsKey] = error.Details;
            if (error.Code == ErrorCodes.SecretRequired)
            {
                extensions[SecretsKey] = error.Details;
            }
        }

        if (error.Reason is not null)
        {
            extensions[ReasonKey] = error.Reason;
        }

        if (error.Field is { Length: > 0 } field)
        {
            extensions[ErrorsKey] = new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [error.Message] };
        }

        var status = ErrorCodes.StatusCodeFor(error.Code) ?? StatusCodes.Status500InternalServerError;
        IResult problem = new CodedResult(error.Code, TypedResults.Problem(statusCode: status, title: Title(error.Code), detail: error.Message, extensions: extensions));
        return error.RetryAfter is { } wait ? new RetryAfterResult(wait, problem) : problem;
    }

    /// <summary>FR-495, §4.113: the 429 <c>RATE_LIMITED</c> answer, with <c>Retry-After</c> in whole seconds.</summary>
    public static async ValueTask WriteRateLimitedAsync(HttpContext http, TimeSpan? retryAfter)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (retryAfter is { } wait)
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        await Problem(ErrorCodes.RateLimited, "Too many requests for this app. Try again after the Retry-After interval.").ExecuteAsync(http);
    }

    /// <summary>FR-495: the 413 answer for a body over the 1 MB cap.</summary>
    public static Task WriteTooLargeAsync(HttpContext http, long limit)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Items[ErrorCodeItem] = ErrorCodes.Validation;
        return TypedResults.Problem(
            statusCode: StatusCodes.Status413PayloadTooLarge,
            title: "Request body too large",
            detail: $"Request bodies are limited to {limit / (1024 * 1024)} MB.",
            extensions: new Dictionary<string, object?> { [ProblemKeys.ErrorCode] = ErrorCodes.Validation }).ExecuteAsync(http);
    }

    private static string Title(string code) => code switch
    {
        EngineErrorCodes.Unauthenticated => "Access token required",
        EngineErrorCodes.AppDisabled => "App disabled",
        EngineErrorCodes.InsufficientScope => "Insufficient scope",
        EngineErrorCodes.AccessRevoked => "Access revoked",
        EngineErrorCodes.NotFound => "Not found",
        ErrorCodes.RateLimited => "Too many requests",
        ErrorCodes.QuotaExceeded => "Quota exceeded",
        ErrorCodes.IdempotencyConflict => "Idempotency key reused",
        ErrorCodes.SecretRequired => "Secret required",
        ErrorCodes.ProviderNotConfigured => "LLM not configured",
        ErrorCodes.InputInvalid => "Invalid input",
        ErrorCodes.Validation => "Invalid request",
        _ => "Request failed",
    };

    private static string Detail(string? code) => code switch
    {
        EngineErrorCodes.Unauthenticated => "A valid access token from the Tevrin auth server is required (Authorization: Bearer).",
        EngineErrorCodes.AppDisabled => "This app is disabled.",
        EngineErrorCodes.InsufficientScope => "The access token doesn't include this workflow's scope.",
        EngineErrorCodes.AccessRevoked => "This app no longer has access to the workflow.",
        _ => "The workflow or run was not found.",
    };

    /// <summary>Sets <c>WWW-Authenticate</c> (when the decision has one), then writes the problem.</summary>
    private sealed class ChallengeResult(string? challenge, IResult problem) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            if (challenge is not null)
            {
                httpContext.Response.Headers[HeaderNames.WWWAuthenticate] = challenge;
            }

            return problem.ExecuteAsync(httpContext);
        }
    }

    /// <summary>Sets <c>Retry-After</c> (whole seconds, at least 1), then writes the problem.</summary>
    private sealed class RetryAfterResult(TimeSpan wait, IResult problem) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return problem.ExecuteAsync(httpContext);
        }
    }

    /// <summary>Records the answer's <c>errorCode</c> for the request counter, then writes it.</summary>
    private sealed class CodedResult(string code, IResult problem) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Items[ErrorCodeItem] = code;
            return problem.ExecuteAsync(httpContext);
        }
    }
}

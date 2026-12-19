using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Domain.Common;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Api.Errors;

/// <summary>
/// The one mapping from error codes to ProblemDetails responses (CLAUDE.md rule 4). Every error body carries an
/// <c>errorCode</c> from <see cref="ErrorCodes"/>; its status comes from <see cref="ErrorCodes.StatusCodeFor"/>.
/// <c>traceId</c> is added by <see cref="Tevrin.Hosting.ProblemDetailsSetup"/>.
/// </summary>
public static class ApiProblems
{
    public const string ErrorCodeKey = Tevrin.Hosting.ProblemKeys.ErrorCode;
    public const string TraceIdKey = Tevrin.Hosting.ProblemKeys.TraceId;
    public const string DetailsKey = "details";
    public const string ReasonKey = "reason";

    /// <summary>The field map of a VALIDATION problem; other codes carry it when the error names its field (<see cref="DomainError.Field"/>).</summary>
    public const string ErrorsKey = "errors";

    /// <summary>FR-81, FR-83: the Tevrin GitHub App's install link on a <c>GITHUB_APP_NOT_INSTALLED</c> problem; FR-144: the
    /// platform's install or connect link on <c>PLATFORM_GIT_NOT_CONNECTED</c>, the App settings link on
    /// <c>PLATFORM_PERMISSION_MISSING</c>.</summary>
    public const string InstallUrlKey = "installUrl";

    /// <summary>FR-144, D-V4-4: the platform (<c>vercel</c>, <c>github_pages</c> …) of a <c>PLATFORM_*</c> problem.</summary>
    public const string PlatformKey = "platform";

    /// <summary>
    /// The <c>errorCode</c> of a 501 contract stub: the endpoint is in the contract (so the client can be built against
    /// it) but not implemented yet. Not in <see cref="ErrorCodes"/>: no implemented endpoint returns it.
    /// </summary>
    public const string NotImplementedCode = "NOT_IMPLEMENTED";

    /// <summary>FR-116: the broken rules on a <c>STACK_INCOMPATIBLE</c> problem, each <c>{layer, option, rule, reason}</c>.</summary>
    public const string ViolationsKey = "violations";

    /// <summary>FR-610 (1.1.0): the agents a <c>PROVIDER_NOT_CONFIGURED</c> or <c>MODEL_UNAVAILABLE</c> problem names, each
    /// <c>{agent, provider, model}</c>.</summary>
    public const string AgentsKey = "agents";

    /// <summary>FR-134: the scopes Tevrin couldn't confirm on a <c>CONNECTION_SCOPE_INSUFFICIENT</c> problem (missing ones are in <c>details</c>).</summary>
    public const string UnverifiableScopesKey = "unverifiableScopes";

    /// <summary>A ProblemDetails result for a domain error (status from the domain's HTTP status map).</summary>
    public static ProblemHttpResult FromError(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var extensions = new Dictionary<string, object?> { [ErrorCodeKey] = error.Code };
        if (error.Details.Count > 0)
        {
            extensions[DetailsKey] = error.Details;
        }

        if (error.Reason is not null)
        {
            extensions[ReasonKey] = error.Reason;
        }

        if (error.Field is { Length: > 0 } field)
        {
            extensions[ErrorsKey] = new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [error.Message] };
        }

        if (error.Code == ErrorCodes.TrackerPermissionMissing && error.Reason is { } settingsLink)
        {
            // FR-167: the App settings link; the frontend reads it as it does PLATFORM_PERMISSION_MISSING's.
            extensions[InstallUrlKey] = settingsLink;
        }

        if (error.UnverifiableScopes.Count > 0)
        {
            extensions[UnverifiableScopesKey] = error.UnverifiableScopes;
        }

        // DomainError.Violations holds pack-defined records (FR-262); the SDLC's are StackViolations. The key is only
        // written when there are some, as before the engine lift.
        var violations = error.Violations.OfType<StackViolation>().Select(v => new Features.Stack.StackViolationDto(v.Layer, v.Option, v.Rule, v.Reason)).ToList();
        if (violations.Count > 0)
        {
            extensions[ViolationsKey] = violations;
        }

        if (error.LlmProblems.Count > 0)
        {
            extensions[AgentsKey] = error.LlmProblems.Select(p => new AgentLlmProblemDto(p.Agent, p.Provider.ToWire(), p.Model)).ToList();
        }

        return TypedResults.Problem(
            title: error.Message,
            statusCode: StatusFor(error.Code),
            extensions: extensions);
    }

    /// <summary>FR-610: one entry of a problem's <c>agents</c>: the agent key, the provider's wire value and the model.</summary>
    public sealed record AgentLlmProblemDto(string Agent, string Provider, string Model);

    public static ProblemHttpResult Of(string code, string title) => FromError(new DomainError(code, title));

    /// <summary>
    /// As <see cref="FromError(DomainError)"/> with the status <paramref name="statusCode"/> instead of the table's, for a
    /// route whose spec row gives a code another status (FR-483: <c>LINK_USED → 410</c> on the verification link, where the
    /// approval links keep 409).
    /// </summary>
    public static ProblemHttpResult FromError(DomainError error, int statusCode)
    {
        var problem = FromError(error);
        problem.ProblemDetails.Status = statusCode;
        problem.ProblemDetails.Type = null; // re-derived from the new status
        return TypedResults.Problem(problem.ProblemDetails);
    }

    /// <summary>501 for an endpoint whose contract is committed but whose behaviour isn't built yet.</summary>
    public static ProblemHttpResult NotImplemented(string title = "This endpoint is not implemented yet.") =>
        TypedResults.Problem(
            title: title,
            statusCode: StatusCodes.Status501NotImplemented,
            extensions: new Dictionary<string, object?> { [ErrorCodeKey] = NotImplementedCode });

    /// <summary>409 <c>GITHUB_APP_NOT_INSTALLED</c> with the App's install link (when an App is registered).</summary>
    public static ProblemHttpResult GitHubAppNotInstalled(string? installUrl, string title = "The Tevrin GitHub App isn't installed on this account or repository.")
    {
        var extensions = new Dictionary<string, object?> { [ErrorCodeKey] = ErrorCodes.GitHubAppNotInstalled };
        if (installUrl is not null)
        {
            extensions[InstallUrlKey] = installUrl;
        }

        return TypedResults.Problem(title: title, statusCode: StatusFor(ErrorCodes.GitHubAppNotInstalled), extensions: extensions);
    }

    /// <summary>
    /// A platform problem (FR-144, D-V4-4): <paramref name="error"/> with <c>platform</c> (the provider's wire value, for the
    /// "{platform}" copy) and, for <c>PLATFORM_GIT_NOT_CONNECTED</c> and <c>PLATFORM_PERMISSION_MISSING</c>, the install,
    /// connect or App settings link (<see cref="DomainError.Reason"/>) as <c>installUrl</c>.
    /// </summary>
    public static ProblemHttpResult Platform(DomainError error, Domain.Entities.DeploymentProvider platform)
    {
        ArgumentNullException.ThrowIfNull(error);
        var extensions = new Dictionary<string, object?>
        {
            [ErrorCodeKey] = error.Code,
            [PlatformKey] = Tevrin.Engine.Domain.Common.EnumStrings.ToWire(platform),
        };
        if (error.Reason is { } link && error.Code is ErrorCodes.PlatformGitNotConnected or ErrorCodes.PlatformPermissionMissing)
        {
            extensions[InstallUrlKey] = link;
        }

        if (error.Reason is { } reason && error.Code == ErrorCodes.DeploymentGroupInvalid)
        {
            extensions[ReasonKey] = reason;
        }

        if (error.Details.Count > 0)
        {
            extensions[DetailsKey] = error.Details;
        }

        if (error.Field is { Length: > 0 } field)
        {
            extensions[ErrorsKey] = new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [error.Message] };
        }

        return TypedResults.Problem(title: error.Message, statusCode: StatusFor(error.Code), extensions: extensions);
    }

    /// <summary>FR-462: the upload's problems on an <c>IMPORT_INVALID</c> problem, each <c>{ path, message }</c>.</summary>
    public const string ProblemsKey = "problems";

    /// <summary>FR-462: the components an import would replace, each <c>{ kind, key }</c>, on its confirmation <c>CONFLICT</c>.</summary>
    public const string ReplacesKey = "replaces";

    /// <summary>FR-462: the <c>reason</c> of the <c>CONFLICT</c> asking to confirm an import's replacements.</summary>
    public const string ConfirmReplaceReason = "confirm_replace";

    /// <summary>400 <c>IMPORT_INVALID</c> (FR-462, §4.103) with every problem in <c>problems</c> and, as text, in <c>details</c>.</summary>
    public static ProblemHttpResult ImportInvalid(IReadOnlyList<Features.Packs.PackImportProblemDto> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        return TypedResults.Problem(
            title: problems.Count == 1 ? "The upload has a problem; nothing was imported." : $"The upload has {problems.Count} problems; nothing was imported.",
            statusCode: StatusFor(ErrorCodes.ImportInvalid),
            extensions: new Dictionary<string, object?>
            {
                [ErrorCodeKey] = ErrorCodes.ImportInvalid,
                [ProblemsKey] = problems,
                [DetailsKey] = problems.Select(p => p.Path.Length == 0 ? p.Message : $"{p.Path}: {p.Message}").ToList(),
            });
    }

    /// <summary>409 <c>CONFLICT</c> (FR-462) asking to confirm an import that replaces <paramref name="replaces"/>.</summary>
    public static ProblemHttpResult ImportConfirm(IReadOnlyList<Features.Packs.PackComponentRefDto> replaces)
    {
        ArgumentNullException.ThrowIfNull(replaces);
        return TypedResults.Problem(
            title: $"The import replaces {replaces.Count} component{(replaces.Count == 1 ? string.Empty : "s")}. Confirm to replace them.",
            statusCode: StatusFor(ErrorCodes.Conflict),
            extensions: new Dictionary<string, object?>
            {
                [ErrorCodeKey] = ErrorCodes.Conflict,
                [ReasonKey] = ConfirmReplaceReason,
                [ReplacesKey] = replaces,
                [DetailsKey] = replaces.Select(r => $"{r.Kind} {r.Key}").ToList(),
            });
    }

    /// <summary>400 <c>STACK_INCOMPATIBLE</c> (FR-116) with the <c>violations</c> extension and the reasons as <c>details</c>.</summary>
    public static ProblemHttpResult StackIncompatible(IReadOnlyList<Domain.Stack.StackViolation> violations)
    {
        ArgumentNullException.ThrowIfNull(violations);
        return FromError(Domain.Stack.StackCompatibility.IncompatibleError(violations));
    }

    public static ProblemHttpResult NotFound(string title = "The resource was not found.") => Of(ErrorCodes.NotFound, title);

    public static ProblemHttpResult Forbidden(string title = "You don't have permission to do that.") => Of(ErrorCodes.Forbidden, title);

    /// <summary>400 <c>VALIDATION</c> with an <c>errors</c> dictionary (field → messages).</summary>
    public static ValidationProblem Validation(IDictionary<string, string[]> errors, string title = "One or more fields are invalid.") =>
        TypedResults.ValidationProblem(
            errors,
            title: title,
            extensions: new Dictionary<string, object?> { [ErrorCodeKey] = ErrorCodes.Validation });

    /// <summary>
    /// 400 <c>VALIDATION</c> from a domain validation error: its details read <c>"field: message"</c>, and an error that
    /// names one <see cref="DomainError.Field"/> (and has no details for it) lists its message under that field, as
    /// <see cref="FromError(DomainError)"/> does.
    /// </summary>
    public static ValidationProblem Validation(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var errors = error.Details
            .Select(d => d.Split(": ", 2))
            .GroupBy(parts => parts.Length == 2 ? parts[0] : string.Empty, parts => parts[^1], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        if (error.Field is { Length: > 0 } field && !errors.ContainsKey(field))
        {
            errors[field] = [error.Message];
        }

        return Validation(errors, error.Message);
    }

    /// <summary>The status for a code; unknown codes are a server bug, so 500.</summary>
    public static int StatusFor(string code) => ErrorCodes.StatusCodeFor(code) ?? StatusCodes.Status500InternalServerError;

    /// <summary>The default <c>errorCode</c> for a bare status (framework-produced errors such as 401/404/429).</summary>
    public static string? DefaultCodeFor(int status) => status switch
    {
        StatusCodes.Status400BadRequest => ErrorCodes.Validation,
        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthenticated,
        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
        StatusCodes.Status405MethodNotAllowed => ErrorCodes.Validation,
        StatusCodes.Status415UnsupportedMediaType => ErrorCodes.Validation,
        StatusCodes.Status409Conflict => ErrorCodes.Conflict,
        StatusCodes.Status429TooManyRequests => ErrorCodes.RateLimited,
        _ => null,
    };

    /// <summary>Writes a ProblemDetails body outside an endpoint (auth handlers, middleware).</summary>
    public static async Task WriteAsync(HttpContext httpContext, string code, string title)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var status = StatusFor(code);
        httpContext.Response.StatusCode = status;
        var service = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await service.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Status = status,
                Title = title,
                Extensions = { [ErrorCodeKey] = code },
            },
        });
    }
}

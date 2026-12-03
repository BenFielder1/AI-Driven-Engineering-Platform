using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Tevrin.Hosting;

/// <summary>The ProblemDetails extension keys every host writes (§6).</summary>
public static class ProblemKeys
{
    public const string ErrorCode = "errorCode";
    public const string TraceId = "traceId";
}

/// <summary>ProblemDetails everywhere (§6): <c>errorCode</c> + <c>traceId</c> on every error body, including
/// framework-produced ones (status-code pages, validation, auth challenges, rate limiting). The host registers its own
/// exception handler.</summary>
public static class ProblemDetailsSetup
{
    /// <param name="services">The host's services.</param>
    /// <param name="defaultErrorCodeFor">The <c>errorCode</c> for a bare status when the body has none (from the host's
    /// error table), or <see langword="null"/> for none.</param>
    public static IServiceCollection AddTevrinProblemDetails(this IServiceCollection services, Func<int, string?> defaultErrorCodeFor)
    {
        ArgumentNullException.ThrowIfNull(defaultErrorCodeFor);
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            if (problem is HttpValidationProblemDetails validation)
            {
                CamelCaseErrorKeys(validation.Errors);
            }

            problem.Extensions[ProblemKeys.TraceId] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

            var status = problem.Status ?? context.HttpContext.Response.StatusCode;
            if (!problem.Extensions.ContainsKey(ProblemKeys.ErrorCode) && defaultErrorCodeFor(status) is { } code)
            {
                problem.Extensions[ProblemKeys.ErrorCode] = code;
            }
        });
        return services;
    }

    /// <summary>
    /// Validation error keys name fields as they appear on the wire: camelCase per path segment
    /// (<c>Git.RepoUrl</c> → <c>git.repoUrl</c>, <c>Channels[0].Target</c> → <c>channels[0].target</c>). The built-in
    /// endpoint validation keys errors by CLR property name; domain validation already uses wire names.
    /// </summary>
    public static void CamelCaseErrorKeys(IDictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        foreach (var key in errors.Keys.ToList())
        {
            var wireKey = string.Join('.', key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
            if (wireKey == key)
            {
                continue;
            }

            var messages = errors[key];
            errors.Remove(key);
            errors[wireKey] = errors.TryGetValue(wireKey, out var existing) ? [.. existing, .. messages] : messages;
        }
    }
}

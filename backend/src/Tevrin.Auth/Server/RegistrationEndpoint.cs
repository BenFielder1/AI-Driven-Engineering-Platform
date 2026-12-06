using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-468, FR-474 (M99 stand-in): <c>POST /connect/register</c> is listed in discovery and rate limited, but initial
/// access tokens (FR-475) and the registration itself arrive in M100. Until then no initial access token can be valid,
/// so every request gets what an invalid one gets: 401 <c>invalid_token</c> (RFC 6750 §3.1, RFC 7591 §3).
/// </summary>
public static class RegistrationEndpoint
{
    public const string InvalidTokenDescription = "The initial access token is missing, invalid or expired.";

    public static IEndpointRouteBuilder MapRegistrationEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost("/" + AuthServerSetup.RegistrationEndpointPath, Register);
        return app;
    }

    private static JsonHttpResult<Dictionary<string, string>> Register(HttpContext context)
    {
        context.Response.Headers[HeaderNames.WWWAuthenticate] =
            $"Bearer error=\"invalid_token\", error_description=\"{InvalidTokenDescription}\"";
        return TypedResults.Json(
            new Dictionary<string, string> { ["error"] = "invalid_token", ["error_description"] = InvalidTokenDescription },
            statusCode: StatusCodes.Status401Unauthorized);
    }
}

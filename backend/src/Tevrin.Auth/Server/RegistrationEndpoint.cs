using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;
using Tevrin.Domain.Apps;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Apps;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-474, FR-475 (1.0.0), RFC 7591, D-1.0.0-15: <c>POST /connect/register</c>. The caller presents an initial access
/// token as a Bearer token (no open registration). The body must match the one profile of
/// <see cref="ClientRegistrationRules"/>. The token is spent and the app and its client are created
/// (<see cref="DeveloperAppStore.CreateAsync"/>, the same as <c>POST /api/apps</c>), owned by the token's user, in one
/// transaction: a refused body or a failed create leaves the token unused. Answers use RFC 7591's wire format, never
/// ProblemDetails: 201 client information, 401 <c>invalid_token</c> (missing, unknown, expired or used token) and 400
/// <c>invalid_client_metadata</c>. The token and the body are never logged (FR-477).
/// </summary>
public static partial class RegistrationEndpoint
{
    public const string InvalidTokenDescription = "The initial access token is missing, invalid or expired.";

    public const string InvalidClientMetadata = "invalid_client_metadata";

    /// <summary>A registration body is at most 64 KB; a larger one gets 400 <c>invalid_client_metadata</c> (RFC 7591 §3.2.2
    /// names no other error for a body it won't accept).</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public static IEndpointRouteBuilder MapRegistrationEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost("/" + AuthServerSetup.RegistrationEndpointPath, RegisterAsync);
        return app;
    }

    private static async Task<IResult> RegisterAsync(
        HttpContext context,
        DeveloperAppStore apps,
        TevrinDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var token = InitialAccessTokenRules.FromAuthorization(context.Request.Headers.Authorization);
        if (!InitialAccessTokenRules.IsWellFormed(token))
        {
            return InvalidToken(context);
        }

        // FR-477: the body is read only up to MaxBodyBytes and never parsed when larger (refused after the token check).
        var bytes = await ReadBodyAsync(context.Request, cancellationToken);
        JsonElement body = default;
        if (bytes is { } read)
        {
            try
            {
                using var document = JsonDocument.Parse(read);
                body = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                body = default;
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var userId = await apps.ClaimInitialAccessTokenAsync(token, cancellationToken);
        if (userId is not { } owner)
        {
            return InvalidToken(context);
        }

        if (bytes is null)
        {
            return MetadataError($"The request body is larger than {MaxBodyBytes / 1024} KB.");
        }

        // Checked after the token (an unauthenticated caller learns nothing); the rollback leaves the token unused.
        var check = ClientRegistrationRules.Check(body);
        if (check.Metadata is not { } metadata)
        {
            return MetadataError(check.Problem!);
        }

        var registration = await apps.RegisterAsync(owner, new DeveloperAppFields(metadata.ClientName, null, metadata.ClientUri), cancellationToken);
        if (registration.Created is not { } created)
        {
            return MetadataError(registration.ErrorCode == ErrorCodes.LimitExceeded
                ? $"The token's user already has {DeveloperAppRules.MaxAppsPerUser} apps."
                : "client_name is already used by another app of the token's user.");
        }

        await transaction.CommitAsync(cancellationToken);
        var app = created.App;
        var logger = loggers.CreateLogger(typeof(RegistrationEndpoint));
        LogRegistered(logger, app.Id);
        AuthTelemetry.ClientRegistered();

        var response = new Dictionary<string, object>
        {
            ["client_id"] = app.ClientId,
            ["client_secret"] = created.ClientSecret,
            ["client_id_issued_at"] = app.CreatedAt.ToUnixTimeSeconds(),
            ["client_secret_expires_at"] = 0,
            [ClientRegistrationRules.ClientName] = app.Name,
            [ClientRegistrationRules.GrantTypes] = new[] { ClientRegistrationRules.ClientCredentials },
            [ClientRegistrationRules.TokenEndpointAuthMethod] = metadata.TokenEndpointAuthMethod,
        };
        if (app.WebsiteUrl is { } uri)
        {
            response[ClientRegistrationRules.ClientUri] = uri;
        }

        return TypedResults.Json(response, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>The body, or <c>null</c> when it is over <see cref="MaxBodyBytes"/> (by <c>Content-Length</c> or as read).</summary>
    private static async Task<ReadOnlyMemory<byte>?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            int read;
            while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > MaxBodyBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }
        }
        catch (BadHttpRequestException)
        {
            // Kestrel's own body limit was hit first.
            return null;
        }

        return buffer.ToArray();
    }

    private static JsonHttpResult<Dictionary<string, string>> InvalidToken(HttpContext context)
    {
        context.Response.Headers[HeaderNames.WWWAuthenticate] =
            $"Bearer error=\"invalid_token\", error_description=\"{InvalidTokenDescription}\"";
        return TypedResults.Json(
            new Dictionary<string, string> { ["error"] = "invalid_token", ["error_description"] = InvalidTokenDescription },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    private static JsonHttpResult<Dictionary<string, string>> MetadataError(string description) =>
        TypedResults.Json(
            new Dictionary<string, string> { ["error"] = InvalidClientMetadata, ["error_description"] = description },
            statusCode: StatusCodes.Status400BadRequest);

    [LoggerMessage(Level = LogLevel.Information, Message = "Developer app {AppId} registered (RFC 7591)")]
    private static partial void LogRegistered(ILogger logger, Guid appId);
}

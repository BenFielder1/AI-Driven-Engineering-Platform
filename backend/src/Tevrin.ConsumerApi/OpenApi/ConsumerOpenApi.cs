using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Tevrin.ConsumerApi.Configuration;
using Tevrin.Hosting;

namespace Tevrin.ConsumerApi.OpenApi;

/// <summary>
/// FR-496: the consumer API's own contract, <c>backend/openapi/consumer-api.json</c>, generated at build (as
/// <c>api.json</c> is) and committed. <c>info.version</c> is the fixed <c>v1</c> (the path version), so builds are
/// deterministic. An OAuth 2 <c>clientCredentials</c> scheme names the token URL <c>{Auth:Issuer}connect/token</c>; the
/// committed file is built with the production issuer (<see cref="ContractIssuer"/>) whatever the build machine's
/// settings, and a document served in Development names the configured one. Every <c>/v1</c> operation requires it and
/// documents its 401, 403 and 429 answers with their <c>errorCode</c>s and headers.
/// </summary>
public static class ConsumerOpenApi
{
    public const string DocumentTitle = "Tevrin consumer API";
    public const string DocumentVersion = "v1";
    public const string SchemeName = "oauth2";

    /// <summary>The issuer the committed contract names: production's auth host (SPEC §9.5).</summary>
    public static Uri ContractIssuer { get; } = new("https://auth.tevrin.dev/");

    /// <summary>Whether the process is the build-time document generator (<c>Microsoft.Extensions.ApiDescription.Server</c>).</summary>
    public static bool IsBuildTimeGeneration =>
        string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, "GetDocument.Insider", StringComparison.Ordinal);

    public static IServiceCollection AddConsumerOpenApi(this IServiceCollection services, Uri? configuredIssuer)
    {
        var issuer = IsBuildTimeGeneration || configuredIssuer is null ? ContractIssuer : configuredIssuer;
        var tokenUrl = ConsumerConfigurationRules.TokenUri(issuer);
        services.AddOpenApi(DocumentVersion, options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = DocumentTitle;
                document.Info.Version = DocumentVersion;
                document.Info.Description = "Start and follow Tevrin workflows from your own software. Authenticate with an access token "
                    + "from the client credentials grant at the token URL, requesting each workflow's scope pack:<slug>.";
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.OAuth2,
                    Description = "OAuth 2 client credentials (RFC 6749 §4.4) from the Tevrin auth server. Request the scope pack:<slug> of each "
                        + "workflow the app has access to. Send the access token as Authorization: Bearer <token>.",
                    Flows = new OpenApiOAuthFlows
                    {
                        ClientCredentials = new OpenApiOAuthFlow
                        {
                            TokenUrl = tokenUrl,
                            Scopes = new Dictionary<string, string>(),
                        },
                    },
                };
                return Task.CompletedTask;
            });
            options.AddOperationTransformer(SecureOperation);
            options.AddSchemaTransformer(DescribeProblemDetails);
            options.AddDocumentTransformer((document, _, _) =>
            {
                HideHostOnlyFields(document);
                LineEndings.Normalise(document);
                return Task.CompletedTask;
            });
        });
        return services;
    }

    /// <summary>The <c>/v1</c> operations need the scheme; their 401, 403 and 429 answers name their codes and headers.</summary>
    private static Task SecureOperation(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.RelativePath?.StartsWith("v1/", StringComparison.OrdinalIgnoreCase) != true
            && !string.Equals(context.Description.RelativePath, "v1", StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, context.Document)] = [] });
        Describe(operation, StatusCodes.Status401Unauthorized, "UNAUTHENTICATED: no access token, or one that is expired or not for this API.", challenge: true);
        Describe(operation, StatusCodes.Status403Forbidden, "APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:<slug>) or ACCESS_REVOKED (the app's access ended).", challenge: true);
        Describe(operation, StatusCodes.Status404NotFound, "NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there.", challenge: false);
        Describe(operation, StatusCodes.Status429TooManyRequests, "RATE_LIMITED: too many requests for this app; retry after Retry-After seconds.", challenge: false);
        return Task.CompletedTask;
    }

    private static void Describe(OpenApiOperation operation, int status, string description, bool challenge)
    {
        if (operation.Responses?.TryGetValue(status.ToString(CultureInfo.InvariantCulture), out var response) != true || response is not OpenApiResponse concrete)
        {
            return;
        }

        concrete.Description = description;
        concrete.Headers ??= new Dictionary<string, IOpenApiHeader>();
        if (challenge)
        {
            concrete.Headers["WWW-Authenticate"] = new OpenApiHeader
            {
                Description = "RFC 6750: Bearer, with error=\"invalid_token\", or error=\"insufficient_scope\" and the scope needed.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            };
        }

        if (status == StatusCodes.Status429TooManyRequests)
        {
            concrete.Headers["Retry-After"] = new OpenApiHeader
            {
                Description = "Seconds until the app may call again.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
            };
        }
    }

    /// <summary>The timeline item's property that only the API host fills (FR-605: an agent run's usage).</summary>
    public const string HostOnlyTimelineProperty = "usage";

    /// <summary>
    /// FR-605 (1.1.0): app runs show no tokens or cost (§4.111), so the timeline item's <c>usage</c> (never written here: it
    /// is null and left out) isn't part of this contract, and neither is its schema.
    /// </summary>
    private static void HideHostOnlyFields(OpenApiDocument document)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return;
        }

        if (schemas.TryGetValue(nameof(Tevrin.Engine.Api.PipelineTimelineItemDto), out var item) && item is OpenApiSchema { Properties: { } properties })
        {
            properties.Remove(HostOnlyTimelineProperty);
        }

        schemas.Remove(nameof(Tevrin.Engine.Api.AgentRunUsageDto));
    }

    /// <summary>ProblemDetails carry <c>errorCode</c> and <c>traceId</c> (§6).</summary>
    private static Task DescribeProblemDetails(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type != typeof(ProblemDetails) && type != typeof(HttpValidationProblemDetails))
        {
            return Task.CompletedTask;
        }

        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
        schema.Properties[ProblemKeys.ErrorCode] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Stable UPPER_SNAKE error code (UNAUTHENTICATED, APP_DISABLED, INSUFFICIENT_SCOPE, ACCESS_REVOKED, NOT_FOUND, RATE_LIMITED, …).",
        };
        schema.Properties[ProblemKeys.TraceId] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Trace id for correlating the error with server logs.",
        };
        return Task.CompletedTask;
    }
}

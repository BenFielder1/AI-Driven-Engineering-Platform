using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Tevrin.Api.Errors;

/// <summary>Documents the <c>errorCode</c>, <c>traceId</c>, <c>details</c>, <c>reason</c>, <c>installUrl</c> and <c>violations</c> extensions on the ProblemDetails
/// schemas, so the generated client types them.</summary>
internal sealed class ProblemDetailsSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type != typeof(ProblemDetails) && type != typeof(HttpValidationProblemDetails))
        {
            return Task.CompletedTask;
        }

        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
        schema.Properties[ApiProblems.ErrorCodeKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Stable UPPER_SNAKE error code from the spec's error table (SPEC §6).",
        };
        schema.Properties[ApiProblems.TraceIdKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Trace id for correlating the error with server logs.",
        };
        schema.Properties[ApiProblems.DetailsKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.Array,
            Items = new OpenApiSchema { Type = JsonSchemaType.String },
            Description = "Individual reasons, when there are several.",
        };
        schema.Properties[ApiProblems.ReasonKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Machine-readable sub-reason for some codes. RESTORE_NOT_ALLOWED: stage_completed, stage_not_reached, other_release_version, corrupted or releasing. SOURCE_ARTIFACT_MISSING: the missing artifact's title (FR-352; details holds its key).",
        };
        schema.Properties[ApiProblems.InstallUrlKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "GITHUB_APP_NOT_INSTALLED: the Tevrin GitHub App's install link, when an App is registered (FR-81, FR-83). PLATFORM_GIT_NOT_CONNECTED: the platform's Git install or connect link; PLATFORM_PERMISSION_MISSING: the Tevrin GitHub App's settings link (FR-143, FR-144).",
        };
        schema.Properties[ApiProblems.PlatformKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "PLATFORM_GIT_NOT_CONNECTED, PLATFORM_PLAN_LIMIT, PLATFORM_PERMISSION_MISSING, PLATFORM_ERROR, PLATFORM_RESOURCE_EXISTS: the platform (vercel, netlify, cloudflare, render, railway, github_pages, fake) for the copy's {platform} (FR-144, D-V4-4).",
        };
        schema.Properties[ApiProblems.ViolationsKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.Array,
            Items = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Required = new HashSet<string> { "layer", "option", "rule", "reason" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["layer"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The choice: frontend, backend, data, vcs, frontendHost, backendHost, databaseHost, local or originModel." },
                    ["option"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The option id that breaks the rule." },
                    ["rule"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The rule id (R1…R12, SPEC §4.17)." },
                    ["reason"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The rule's reason text." },
                },
            },
            Description = "STACK_INCOMPATIBLE: each broken compatibility rule (FR-116).",
        };
        schema.Properties[ApiProblems.AgentsKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.Array,
            Items = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Required = new HashSet<string> { "agent", "provider", "model" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["agent"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The agent key (e.g. code_review, or a pack agent's key)." },
                    ["provider"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The provider's wire value (anthropic, openai, gemini, xai, mistral, openrouter, ollama, fake)." },
                    ["model"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The model the agent would run on." },
                },
            },
            Description = "PROVIDER_NOT_CONFIGURED and MODEL_UNAVAILABLE on a run start or an LLM settings change: each agent and the provider (no usable connection) or model (retired) it would run on (FR-610).",
        };
        return Task.CompletedTask;
    }
}

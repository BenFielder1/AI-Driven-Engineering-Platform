using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// FR-453, FR-454, FR-458, FR-459 (1.0.0): what a component must be to be saved, whether it comes from the builder's
/// editor or an import, so the two can't drift. Each check returns the first problem (a <c>VALIDATION</c> error naming
/// its field, or <c>LIMIT_EXCEEDED</c> for a prompt or schema over its size) or <c>null</c>.
/// </summary>
public static class UserPackComponentChecks
{
    /// <summary>A component or pack title is at most this many characters after trimming.</summary>
    public const int TitleMaxLength = 200;

    /// <summary>An agent's model preference is at most this many characters.</summary>
    public const int ModelMaxLength = 200;

    /// <summary>FR-453: a title, a non-empty prompt within its limit, a short model name, and only the pack's own tools
    /// (<paramref name="packTools"/>).</summary>
    public static DomainError? Agent(
        string? title, string? description, string? prompt, string? model, IReadOnlyList<string> tools, IReadOnlyCollection<string> packTools) =>
        UserPackEdits.CheckTitle(title, TitleMaxLength)
        ?? (string.IsNullOrWhiteSpace(prompt) ? Invalid("prompt", "A prompt is required.") : PackLimits.CheckPrompt(prompt))
        ?? (model?.Trim().Length > ModelMaxLength ? Invalid("model", $"Use at most {ModelMaxLength} characters.") : null)
        ?? UserPackEdits.CheckAgentTools(tools, packTools)
        ?? UserPackEdits.CheckText(("title", title), ("description", description), ("prompt", prompt), ("model", model));

    /// <summary>FR-454: a title; a schema only on a <c>json</c> template (valid JSON Schema, draft 2020-12, within 100 KB,
    /// storable as <c>jsonb</c>) and a skeleton only on a <c>markdown</c> one.</summary>
    public static DomainError? Template(string? title, UserPackArtifactFormat format, string? schema, string? skeleton) =>
        UserPackEdits.CheckTitle(title, TitleMaxLength)
        ?? UserPackEdits.CheckTemplate(format, schema is not null, skeleton is not null)
        ?? PackLimits.CheckSchema(schema)
        ?? (schema is not null && UserPackCompiler.SchemaProblem(schema) is { } problem ? Invalid("schema", problem) : null)
        ?? UserPackEdits.CheckStoredJson("schema", schema)
        ?? UserPackEdits.CheckText(("title", title), ("skeleton", skeleton));

    /// <summary>FR-458: a title and settings (<paramref name="config"/>, JSON object text) that are storable and valid for
    /// <paramref name="kind"/>, naming only <paramref name="packAgents"/>. Every settings problem is returned.</summary>
    public static IReadOnlyList<DomainError> Flow(string? title, UserPackFlowKind kind, string config, IReadOnlyCollection<string> packAgents)
    {
        ArgumentNullException.ThrowIfNull(config);
        if ((UserPackEdits.CheckTitle(title, TitleMaxLength)
            ?? UserPackEdits.CheckStoredJson("config", config)
            ?? UserPackEdits.CheckText(("title", title))) is { } error)
        {
            return [error];
        }

        return UserPackFlows.Parse(kind, config, packAgents).Errors;
    }

    /// <summary>
    /// FR-455, §4.107: a title; a description (the text the model sees, ≤ 4,000 characters); an input schema that is a valid
    /// JSON Schema (draft 2020-12) object with <c>"type": "object"</c>, within 100 KB and storable; then the method, URL,
    /// headers and tier (<see cref="HttpToolRules.CheckDefinition"/>). Every problem is returned.
    /// </summary>
    public static IReadOnlyList<DomainError> Tool(
        string? title, string? description, string? inputSchema, string? method, string? url, IReadOnlyDictionary<string, string>? headers, ToolTier tier)
    {
        if ((UserPackEdits.CheckTitle(title, TitleMaxLength)
            ?? UserPackEdits.CheckText(("title", title), ("description", description), ("url", url))) is { } error)
        {
            return [error];
        }

        var errors = new List<DomainError>();
        if (string.IsNullOrWhiteSpace(description))
        {
            errors.Add(Invalid("description", "A description is required: it is what the model reads to decide when to call the tool."));
        }
        else if (description.Trim().Length > HttpToolRules.MaxDescriptionLength)
        {
            errors.Add(Invalid("description", $"Use at most {HttpToolRules.MaxDescriptionLength} characters."));
        }

        var schema = inputSchema ?? string.Empty;
        if (string.IsNullOrWhiteSpace(inputSchema))
        {
            errors.Add(Invalid("inputSchema", "An input schema is required."));
        }
        else if (SchemaError(schema) is { } schemaError)
        {
            errors.Add(schemaError);
        }

        errors.AddRange(HttpToolRules.CheckDefinition(method, url, headers, tier, schema));
        return errors;
    }

    /// <summary>FR-459: a title and, in <c>yaml</c> mode, the YAML; in <c>canvas</c> mode the document (a JSON object within
    /// 500 KB and 60 nodes, storable as <c>jsonb</c>).</summary>
    public static DomainError? Pipeline(string? title, UserPackPipelineMode mode, string? yaml, string? canvas = null) =>
        UserPackEdits.CheckTitle(title, TitleMaxLength)
        ?? UserPackEdits.CheckPipeline(mode, yaml, canvas)
        ?? (mode == UserPackPipelineMode.Canvas && PackLimits.CheckCanvas(canvas) is { } limit ? limit with { Field = "canvas" } : null)
        ?? (PackLimits.CheckYaml(yaml) is { } yamlLimit ? yamlLimit with { Field = "yaml" } : null)
        ?? (mode == UserPackPipelineMode.Canvas ? UserPackEdits.CheckStoredJson("canvas", canvas) : null)
        ?? UserPackEdits.CheckText(("title", title), ("yaml", yaml));

    private static DomainError? SchemaError(string schema)
    {
        if (PackLimits.CheckSchema(schema) is { } tooLarge)
        {
            return tooLarge with { Field = "inputSchema" };
        }

        if (UserPackCompiler.SchemaProblem(schema) is { } problem)
        {
            return Invalid("inputSchema", problem);
        }

        return IsObjectSchema(schema)
            ? UserPackEdits.CheckStoredJson("inputSchema", schema)
            : Invalid("inputSchema", "A tool's input schema is an object schema: \"type\": \"object\".");
    }

    private static bool IsObjectSchema(string schema)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(schema);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == System.Text.Json.JsonValueKind.String
                && type.GetString() == "object";
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private static DomainError Invalid(string field, string message) => new(EngineErrorCodes.Validation, message) { Field = field };
}

using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-452–FR-459 (1.0.0): the rules of editing a user pack's components that aren't keys or limits
/// (<see cref="PackKeys"/>, <see cref="PackLimits"/>). Pure; each check returns <c>null</c> or a <c>VALIDATION</c> error
/// naming its request field.
/// </summary>
public static class UserPackEdits
{
    /// <summary>
    /// FR-453: the prompt version after saving <paramref name="newPrompt"/> over <paramref name="oldPrompt"/> at
    /// <paramref name="oldVersion"/>: one more when the text changed (line endings aside), else unchanged, so a title-only
    /// save keeps it.
    /// </summary>
    public static int NextPromptVersion(string oldPrompt, int oldVersion, string newPrompt)
    {
        ArgumentNullException.ThrowIfNull(oldPrompt);
        ArgumentNullException.ThrowIfNull(newPrompt);
        return string.Equals(oldPrompt.ReplaceLineEndings("\n"), newPrompt.ReplaceLineEndings("\n"), StringComparison.Ordinal)
            ? oldVersion
            : oldVersion + 1;
    }

    /// <summary>FR-453: an agent may list only the pack's own tools (<paramref name="packTools"/>), each once.</summary>
    public static DomainError? CheckAgentTools(IReadOnlyList<string> tools, IReadOnlyCollection<string> packTools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(packTools);
        if (tools.Distinct(StringComparer.Ordinal).Count() != tools.Count)
        {
            return Invalid("tools", "A tool is listed twice.");
        }

        var unknown = tools.FirstOrDefault(t => !packTools.Contains(t, StringComparer.Ordinal));
        return unknown is null ? null : Invalid("tools", $"'{unknown}' isn't one of this pack's tools.");
    }

    /// <summary>
    /// FR-454: a schema belongs only to a <c>json</c> template and a skeleton only to a <c>markdown</c> one. (Whether the
    /// schema is valid JSON Schema is the engine runtime's check, as for an official pack's schemas.)
    /// </summary>
    public static DomainError? CheckTemplate(UserPackArtifactFormat format, bool hasSchema, bool hasSkeleton)
    {
        if (hasSchema && format != UserPackArtifactFormat.Json)
        {
            return Invalid("schema", "Only a json template has a schema.");
        }

        return hasSkeleton && format != UserPackArtifactFormat.Markdown
            ? Invalid("skeleton", "Only a markdown template has a skeleton.")
            : null;
    }

    /// <summary>FR-458: a flow's settings are a JSON object.</summary>
    public static DomainError? CheckFlowConfig(bool isObject) =>
        isObject ? null : Invalid("config", "A flow's settings are a JSON object.");

    /// <summary>
    /// FR-459: a <c>yaml</c> pipeline is saved with its YAML text, a <c>canvas</c> one with its document (a JSON object,
    /// <paramref name="canvas"/>). Either may be invalid as a pipeline: compiling it is the validate endpoint's and the
    /// run's (FR-460); only a run or a publish needs it to compile.
    /// </summary>
    public static DomainError? CheckPipeline(UserPackPipelineMode mode, string? yaml, string? canvas = null)
    {
        if (mode == UserPackPipelineMode.Canvas)
        {
            return IsObject(canvas) ? null : Invalid("canvas", "A canvas pipeline needs its document: { nodes, edges }.");
        }

        return string.IsNullOrWhiteSpace(yaml) ? Invalid("yaml", "A yaml pipeline needs its YAML.") : null;
    }

    private static bool IsObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>FR-452: a pack's title is 1–200 characters after trimming.</summary>
    public static DomainError? CheckTitle(string? title, int maxLength) =>
        string.IsNullOrWhiteSpace(title) ? Invalid("title", "A title is required.")
        : title.Trim().Length > maxLength ? Invalid("title", $"Use at most {maxLength} characters.")
        : null;

    /// <summary>§4.104: text a pack stores can't contain U+0000 (PostgreSQL <c>text</c> and <c>jsonb</c> refuse it); the
    /// first of <paramref name="fields"/> that does is <c>VALIDATION</c>.</summary>
    public static DomainError? CheckText(params (string Field, string? Text)[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var bad = fields.FirstOrDefault(f => !StoredJson.IsStorableText(f.Text));
        return bad.Field is null ? null : Invalid(bad.Field, "Remove the NUL character.");
    }

    /// <summary>§4.104: JSON a pack stores must read back from <c>jsonb</c> unchanged (<see cref="StoredJson"/>).</summary>
    public static DomainError? CheckStoredJson(string field, string? json) =>
        json is not null && StoredJson.Problem(json) is { } problem ? Invalid(field, problem) : null;

    private static DomainError Invalid(string field, string message) =>
        new(EngineErrorCodes.Validation, message) { Field = field };
}

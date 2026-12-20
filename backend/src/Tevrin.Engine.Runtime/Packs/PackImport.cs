using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-453: an agent read from <c>agents/&lt;key&gt;.md</c>. <see cref="PromptVersion"/> is the front matter's
/// <c>prompt_version</c>, or <c>null</c>.</summary>
public sealed record ImportedAgent(
    string Path, string Key, string Title, string Description, string Prompt, int? PromptVersion, string? Model, IReadOnlyList<string> Tools)
{
    /// <summary>FR-609 (1.1.0): the front matter's <c>provider</c> (with <see cref="Model"/>), or <c>null</c>.</summary>
    public Tevrin.Engine.Domain.Entities.LlmProvider? Provider { get; init; }

    /// <summary>FR-623 (1.1.0): the front matter names the agent's <c>key</c>. An official pack's prompt template is then
    /// for that agent only (its <c>agent:</c>); without it the template may serve several agents (a shared validator
    /// prompt).</summary>
    public bool DeclaresKey { get; init; }
}

/// <summary>FR-454: a template's settings from the manifest's <c>artifacts:</c> entry.</summary>
public sealed record ImportedTemplateMeta(
    string Title, UserPackArtifactFormat Format, string? Skeleton, ArtifactApproval Approval, CascadeMode Cascade, bool Input, ArtifactScope Scope);

/// <summary>FR-454: a template from the manifest (<see cref="Meta"/>) and/or <c>artifacts/&lt;key&gt;.schema.json</c>
/// (<see cref="Schema"/>, with its <c>title</c> keyword as <see cref="SchemaTitle"/>).</summary>
public sealed record ImportedTemplate(string Path, string Key, ImportedTemplateMeta? Meta, string? Schema, string? SchemaTitle);

/// <summary>FR-458: a flow read from <c>flows/&lt;key&gt;.flow.yaml</c>; <see cref="Config"/> is its settings as JSON.</summary>
public sealed record ImportedFlow(string Path, string Key, string Title, UserPackFlowKind Kind, string Config);

/// <summary>FR-459: a pipeline from <c>pipelines/&lt;key&gt;.pipeline.yaml</c> (<see cref="Yaml"/>), or a canvas document
/// from <c>pipelines/&lt;key&gt;.canvas.json</c> (<see cref="Canvas"/>, imported in <c>canvas</c> mode as written;
/// <see cref="Yaml"/> is then empty). <see cref="Title"/> is the manifest's, else the YAML's <c>title:</c>, else
/// <c>null</c>.</summary>
public sealed record ImportedPipeline(string Path, string Key, string? Title, string Yaml, string? Canvas = null);

/// <summary>FR-455 (M91): an HTTP tool read from <c>tools/&lt;key&gt;.tool.json</c> (no secret values: headers name secrets
/// as <c>{{secret.NAME}}</c>). <see cref="Tier"/> is <c>null</c> when the file gives none (the method's minimum).</summary>
public sealed record ImportedTool(
    string Path,
    string Key,
    string Title,
    string Description,
    string InputSchema,
    string Method,
    string Url,
    IReadOnlyDictionary<string, string> Headers,
    ToolTier? Tier);

/// <summary>The components an upload holds and every problem reading them.</summary>
public sealed record PackImport(
    IReadOnlyList<ImportedAgent> Agents,
    IReadOnlyList<ImportedTemplate> Templates,
    IReadOnlyList<ImportedFlow> Flows,
    IReadOnlyList<ImportedPipeline> Pipelines,
    IReadOnlyList<PackImportProblem> Problems)
{
    /// <summary>FR-455 (M91): the upload's tools.</summary>
    public IReadOnlyList<ImportedTool> Tools { get; init; } = [];

    /// <summary>FR-513 (M94): the upload's rules.</summary>
    public IReadOnlyList<ImportedRule> Rules { get; init; } = [];

    /// <summary>FR-522 (M101): the manifest's secret declarations (name, description, who provides it; never a value).</summary>
    public IReadOnlyList<UserPackSecret> Secrets { get; init; } = [];

    public bool IsEmpty => Agents.Count + Templates.Count + Tools.Count + Rules.Count + Flows.Count + Pipelines.Count == 0;
}

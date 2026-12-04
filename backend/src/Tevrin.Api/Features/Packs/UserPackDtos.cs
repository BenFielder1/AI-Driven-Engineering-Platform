using System.Text.Json;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Api.Features.Packs;

// FR-452–FR-459 (1.0.0, M89): a user pack and its components as the builder edits them. Every editable row carries its
// concurrency token as `version` (xmin): an update sends it back, and a stale one is 409 CONFLICT.

/// <summary>FR-452: how many of each component a user pack holds.</summary>
public sealed record UserPackCountsDto(int Agents, int Artifacts, int Tools, int Flows, int Pipelines, int Secrets);

/// <summary>FR-452: an engine project's own user pack. <c>slug</c> stays <c>null</c> until it is first published.</summary>
public sealed record UserPackDto(Guid Id, string? Slug, string Title, UserPackCountsDto Counts, uint Version);

/// <summary>FR-452: rename the pack (1–200 characters); <c>version</c> is the pack's token.</summary>
public sealed record UpdateUserPackRequest(string? Title, uint Version);

/// <summary>
/// FR-453: an agent. <c>promptVersion</c> goes up by one whenever the prompt text changes. <c>usedBy</c> is what uses it,
/// the list a refused delete names (§4.103): the keys of the <c>yaml</c> pipelines whose stages bind it (by key or
/// prompt), in key order, then the flows that arrange it as <c>flow &lt;key&gt;</c>, in key order.
/// </summary>
public sealed record PackAgentDto(
    string Key,
    string Title,
    string Description,
    string Prompt,
    int PromptVersion,
    string? Model,
    IReadOnlyList<string> Tools,
    IReadOnlyList<string> UsedBy,
    uint Version);

/// <summary>FR-453: a new agent (key: lower-case kebab, 3–40 characters). <c>tools</c> name the pack's own tools.</summary>
public sealed record CreatePackAgentRequest(string? Key, string? Title, string? Description, string? Prompt, string? Model, IReadOnlyList<string>? Tools);

/// <summary>FR-453: replace an agent's fields; the key is the route's.</summary>
public sealed record UpdatePackAgentRequest(string? Title, string? Description, string? Prompt, string? Model, IReadOnlyList<string>? Tools, uint Version);

/// <summary>FR-454: an artefact template. <c>schema</c> is a JSON Schema (draft 2020-12) for a <c>json</c> template;
/// <c>skeleton</c> the starting text of a <c>markdown</c> one. <c>usedBy</c> are the keys of the <c>yaml</c> pipelines that
/// declare it, in key order (§4.103: a used template can't be deleted).</summary>
public sealed record PackArtifactTemplateDto(
    string Key,
    string Title,
    UserPackArtifactFormat Format,
    JsonElement? Schema,
    string? Skeleton,
    ArtifactApproval Approval,
    CascadeMode Cascade,
    bool Input,
    ArtifactScope Scope,
    IReadOnlyList<string> UsedBy,
    uint Version);

/// <summary>FR-454: a new artefact template (key: lower-case snake_case).</summary>
public sealed record CreatePackArtifactTemplateRequest(
    string? Key,
    string? Title,
    UserPackArtifactFormat Format,
    JsonElement? Schema,
    string? Skeleton,
    ArtifactApproval Approval,
    CascadeMode Cascade,
    bool Input,
    ArtifactScope Scope);

/// <summary>FR-454: replace an artefact template's fields; the key is the route's.</summary>
public sealed record UpdatePackArtifactTemplateRequest(
    string? Title,
    UserPackArtifactFormat Format,
    JsonElement? Schema,
    string? Skeleton,
    ArtifactApproval Approval,
    CascadeMode Cascade,
    bool Input,
    ArtifactScope Scope,
    uint Version);

/// <summary>FR-458: a communication flow; <c>config</c> is its kind's settings object. <c>usedBy</c> are the keys of the
/// pipelines that place it, in key order (empty until canvas pipelines place flows, M92).</summary>
public sealed record PackFlowDto(string Key, string Title, UserPackFlowKind Kind, JsonElement Config, IReadOnlyList<string> UsedBy, uint Version);

/// <summary>FR-458: a new flow.</summary>
public sealed record CreatePackFlowRequest(string? Key, string? Title, UserPackFlowKind Kind, JsonElement? Config);

/// <summary>FR-458: replace a flow's fields; the key is the route's.</summary>
public sealed record UpdatePackFlowRequest(string? Title, UserPackFlowKind Kind, JsonElement? Config, uint Version);

/// <summary>FR-459: a pipeline. In M89 only <c>yaml</c> mode is saved (canvas mode arrives with the canvas editor).
/// Its id is its key while the pack is in the builder (§4.105).</summary>
public sealed record UserPackPipelineDto(string Key, string Title, UserPackPipelineMode Mode, string? Yaml, uint Version);

/// <summary>FR-459: a new pipeline.</summary>
public sealed record CreatePackPipelineRequest(string? Key, string? Title, UserPackPipelineMode Mode, string? Yaml);

/// <summary>FR-459: replace a pipeline's fields; the key is the route's.</summary>
public sealed record UpdatePackPipelineRequest(string? Title, UserPackPipelineMode Mode, string? Yaml, uint Version);

/// <summary>FR-462: a component by kind (<c>agent</c>, <c>artifact</c>, <c>tool</c>, <c>rule</c>, <c>flow</c>,
/// <c>pipeline</c>) and key.</summary>
public sealed record PackComponentRefDto(string Kind, string Key);

/// <summary>FR-462: what an import added and replaced, and the pack after it.</summary>
public sealed record PackImportResultDto(IReadOnlyList<PackComponentRefDto> Added, IReadOnlyList<PackComponentRefDto> Replaced, UserPackDto Pack);

/// <summary>FR-462, §4.103: one problem with an upload, at the file (or zip entry) it is about; <c>path</c> is empty for
/// the upload as a whole.</summary>
public sealed record PackImportProblemDto(string Path, string Message);

/// <summary>
/// FR-462: the problem body of an import that changed nothing. 400 <c>IMPORT_INVALID</c> lists every problem in
/// <c>problems</c>; 409 <c>CONFLICT</c> with <c>reason: confirm_replace</c> lists the components the import would replace
/// in <c>replaces</c> (send the same upload again with <c>confirm=true</c>); 409 <c>LIMIT_EXCEEDED</c> names the limit in
/// <c>reason</c>. <c>details</c> repeats the lists as text.
/// </summary>
public sealed record PackImportProblemDetailsDto(string Title, int Status, string ErrorCode)
{
    public string? Reason { get; init; }

    public IReadOnlyList<string>? Details { get; init; }

    public IReadOnlyList<PackImportProblemDto>? Problems { get; init; }

    public IReadOnlyList<PackComponentRefDto>? Replaces { get; init; }

    public string? TraceId { get; init; }
}

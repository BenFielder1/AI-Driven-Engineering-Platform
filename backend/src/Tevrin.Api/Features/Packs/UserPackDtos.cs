using System.Text.Json;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Api.Features.Packs;

// FR-452–FR-459 (1.0.0, M89): a user pack and its components as the builder edits them. Every editable row carries its
// concurrency token as `version` (xmin): an update sends it back, and a stale one is 409 CONFLICT.

/// <summary>FR-452: how many of each component a user pack holds (<c>rules</c>: FR-513, M94).</summary>
public sealed record UserPackCountsDto(int Agents, int Artifacts, int Tools, int Flows, int Pipelines, int Secrets, int Rules);

/// <summary>FR-452: an engine project's own user pack. <c>slug</c> stays <c>null</c> until it is first published.
/// <c>readiness</c> (FR-467) is the Overview checklist.</summary>
public sealed record UserPackDto(Guid Id, string? Slug, string Title, UserPackCountsDto Counts, uint Version, UserPackReadinessDto Readiness)
{
    /// <summary>FR-624 (1.1.0): <c>official</c> while the project follows an official pack (<c>id</c>, <c>slug</c> and
    /// <c>version</c> are then the official pack's, and the first saved change makes the copy), <c>copy</c> for its project
    /// copy, <c>own</c> for a pack of the project's own.</summary>
    public PackSourceDto Source { get; init; }

    /// <summary>FR-624: the official pack id (e.g. <c>careers</c>) the pack follows or was copied from; <c>null</c> for a pack
    /// of the project's own.</summary>
    public string? Origin { get; init; }
}

/// <summary>FR-467: one pipeline's diagnostic counts (every diagnostic is an error today, so <c>warnings</c> is 0).</summary>
public sealed record PipelineReadinessDto(string Key, string Title, UserPackPipelineMode Mode, int Errors, int Warnings);

/// <summary>FR-467, §4.122: the hosts tools send a secret to that no Owner has confirmed (calls there are refused).</summary>
public sealed record UnconfirmedSecretHostsDto(string Name, IReadOnlyList<string> Hosts);

/// <summary>
/// FR-467: whether the pack is ready. <c>pipelines</c> in key order; <c>unusedComponents</c> the agents, artefact templates,
/// tools, flows and rules no pipeline uses (<c>kind</c>: <c>agent</c>, <c>artifact</c>, <c>tool</c>, <c>flow</c>, <c>rule</c>);
/// <c>missingSecrets</c> the secret names tools use that have no value. <c>canRun</c>: at least one pipeline compiles (a
/// draft run pins the valid pipelines, FR-466); <c>canPublish</c>: every pipeline compiles and no secret is missing.
/// <c>rules</c> (FR-514, M94): each rule's problem count, in key order; a rule with any keeps the pack from running and
/// publishing (<c>canRun</c> and <c>canPublish</c> are then false).
/// </summary>
public sealed record UserPackReadinessDto(
    IReadOnlyList<PipelineReadinessDto> Pipelines,
    IReadOnlyList<PackComponentRefDto> UnusedComponents,
    IReadOnlyList<string> MissingSecrets,
    IReadOnlyList<UnconfirmedSecretHostsDto> UnconfirmedSecretHosts,
    bool CanRun,
    bool CanPublish,
    IReadOnlyList<RuleReadinessDto> Rules);

/// <summary>FR-452: rename the pack (1–200 characters); <c>version</c> is the pack's token.</summary>
public sealed record UpdateUserPackRequest(string? Title, uint Version);

/// <summary>
/// FR-453: an agent. <c>promptVersion</c> goes up by one whenever the prompt text changes. <c>usedBy</c> is what uses it,
/// the list a refused delete names (§4.103): the keys of the <c>yaml</c> pipelines whose stages bind it (by key or
/// prompt), in key order, then the flows that arrange it as <c>flow &lt;key&gt;</c>, in key order.
/// FR-609 (1.1.0): <c>llm</c> is the agent's LLM choice, part of the pack (<c>null</c>: the project default). A model saved
/// before 1.1.0 without a provider is matched to one by the model catalog; one the catalog doesn't know is kept, shown in
/// <c>model</c> with <c>llmWarning</c> and <c>llm</c> <c>null</c>, and runs on the project's provider as before.
/// <c>model</c> is deprecated: read <c>llm</c>.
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
    uint Version,
    Projects.AgentLlmChoiceDto? Llm,
    string? LlmWarning);

/// <summary>FR-453: a new agent (key: lower-case kebab, 3–40 characters). <c>tools</c> name the pack's own tools.
/// FR-609: <c>llm</c> is the agent's provider and model (omitted or <c>null</c>: the project default); the free-text
/// <c>model</c> is deprecated and used only when <c>llm</c> is absent.</summary>
public sealed record CreatePackAgentRequest(
    string? Key, string? Title, string? Description, string? Prompt, string? Model, IReadOnlyList<string>? Tools, Projects.AgentLlmChoiceDto? Llm = null);

/// <summary>FR-453: replace an agent's fields; the key is the route's. FR-609: <c>llm</c> sets the provider and model;
/// <c>useProjectDefault: true</c> clears them (the project default); with neither (nor the deprecated <c>model</c>) the
/// saved choice is kept. A provider this deployment disabled is 400 <c>LLM_PROVIDER_UNAVAILABLE</c>.</summary>
public sealed record UpdatePackAgentRequest(
    string? Title,
    string? Description,
    string? Prompt,
    string? Model,
    IReadOnlyList<string>? Tools,
    uint Version,
    Projects.AgentLlmChoiceDto? Llm = null,
    bool? UseProjectDefault = null);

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

/// <summary>
/// FR-459: a pipeline: in <c>canvas</c> mode its document (<c>canvas</c>, §4.106: <c>{ nodes, edges }</c>), in <c>yaml</c>
/// mode its text (<c>yaml</c>); the other is <c>null</c>. Its id is its key while the pack is in the builder (§4.105). A
/// saved pipeline may be invalid; <c>…/validate</c> lists its diagnostics.
/// </summary>
public sealed record UserPackPipelineDto(string Key, string Title, UserPackPipelineMode Mode, string? Yaml, JsonElement? Canvas, uint Version);

/// <summary>FR-459: a new pipeline: <c>yaml</c> mode with <c>yaml</c>, or <c>canvas</c> mode with <c>canvas</c> (a JSON
/// object, ≤ 500 KB and 60 nodes).</summary>
public sealed record CreatePackPipelineRequest(string? Key, string? Title, UserPackPipelineMode Mode, string? Yaml, JsonElement? Canvas = null);

/// <summary>FR-459: replace a pipeline's fields; the key is the route's.</summary>
public sealed record UpdatePackPipelineRequest(string? Title, UserPackPipelineMode Mode, string? Yaml, uint Version, JsonElement? Canvas = null);

/// <summary>FR-460: what to validate instead of the saved pipeline (an unsaved edit): <c>canvas</c> (canvas mode) or
/// <c>yaml</c> (yaml mode). With neither, the saved pipeline is validated.</summary>
public sealed record ValidatePackPipelineRequest(JsonElement? Canvas, string? Yaml);

/// <summary>
/// FR-460: one diagnostic. <c>code</c> is a <c>CANVAS_*</c> or <c>DEF_*</c> code; <c>nodeId</c> and <c>edgeId</c> name the
/// canvas node or edge when known. A canvas problem's <c>path</c> points into the document (<c>nodes[1].data.agent</c>,
/// <c>edges[0]</c>); a definition problem's into the compiled definition (<c>stages[1].gate</c>), with the node that stage
/// came from.
/// </summary>
public sealed record PipelineDiagnosticDto(string Code, string Message, string? NodeId, string? EdgeId, string Path);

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

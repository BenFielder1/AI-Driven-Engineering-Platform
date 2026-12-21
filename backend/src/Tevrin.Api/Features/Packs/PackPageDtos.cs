using System.Text.Json.Serialization;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-624 (1.1.0): where an engine project's pack content comes from: <c>own</c> (a user pack authored in the project),
/// <c>official</c> (the project follows an official pack, unchanged, as Tevrin updates it) or <c>copy</c> (a project copy
/// of an official pack, made by its first saved change).
/// </summary>
public enum PackSourceDto
{
    [JsonStringEnumMemberName("own")]
    Own = 0,

    [JsonStringEnumMemberName("official")]
    Official = 1,

    [JsonStringEnumMemberName("copy")]
    Copy = 2,
}

/// <summary>FR-624: one component that differs: <c>kind</c> as a component reference's (<c>agent</c>, <c>artifact</c>,
/// <c>tool</c>, <c>rule</c>, <c>flow</c>, <c>pipeline</c>) or <c>secret</c> (a declaration: its description, who provides
/// it or its hosts), its key (a secret's name), and how.</summary>
public sealed record PackComponentDifferenceDto(string Kind, string Key, PackComponentChange Change);

/// <summary>
/// FR-624, §4.131: the "Edited copy of …" banner. <c>originPackId</c>, <c>originSlug</c> and <c>originTitle</c> name the
/// official pack; <c>differences</c> are the project's own edits (the copy against the content it started from);
/// <c>newerOriginAvailable</c> is true when Tevrin changed the official pack since the copy was made, and
/// <c>originUpdates</c> are those changes (the starting content against the official pack now; empty when there are none).
/// Nothing merges by itself: discarding the copy follows the official pack again.
/// </summary>
public sealed record PackCopyDto(
    Guid OriginPackId,
    string OriginSlug,
    string OriginTitle,
    bool NewerOriginAvailable,
    IReadOnlyList<PackComponentDifferenceDto> Differences,
    IReadOnlyList<PackComponentDifferenceDto> OriginUpdates);

/// <summary>FR-624: <c>POST …/pack/discard-changes</c>: <c>version</c> is the copy's token (<c>version</c> of
/// <c>GET …/pack</c> or of the summary).</summary>
public sealed record DiscardPackChangesRequest(uint Version);

/// <summary>FR-626: a pipeline on the Pack page: its graph (FR-449's DTO; <c>null</c> when it doesn't compile) and its
/// problem count.</summary>
public sealed record PackPagePipelineDto(string Key, string Title, DefinitionGraphDto? Graph, int Errors);

/// <summary>FR-626: an agent as a role card: its purpose (the description), the model and provider it runs on (its own
/// choice, else the pipeline's; <c>null</c> for the project default), the tools it may call, and the artefacts it reads
/// and writes in the pack's pipelines.</summary>
public sealed record PackRoleCardDto(
    string Key,
    string Title,
    string Purpose,
    string? Model,
    Engine.Domain.Entities.LlmProvider? Provider,
    IReadOnlyList<string> Tools,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Writes);

/// <summary>FR-626: a gate and what it decides: its pipeline and stage, and the stage's gate (type, approval modes, the
/// artefact it approves and its description).</summary>
public sealed record PackPageGateDto(string Pipeline, string StageId, string StageTitle, PipelineStageGateDto Gate);

/// <summary>FR-626: an artefact template.</summary>
public sealed record PackPageArtifactDto(
    string Key, string Title, UserPackArtifactFormat Format, ArtifactScope Scope, ArtifactApproval Approval, bool Input);

/// <summary>FR-626: a rule in words (<c>RuleWords</c>), with the hosts a data source reaches.</summary>
public sealed record PackPageRuleDto(string Key, string Title, UserPackRuleType Type, IReadOnlyList<string> Words, IReadOnlyList<string> Hosts);

/// <summary>FR-626: an HTTP tool and the host it reaches.</summary>
public sealed record PackPageToolDto(string Key, string Title, string Description, string Method, string? Host, ToolTier Tier);

/// <summary>FR-626: a secret the pack needs: who provides it and the hosts it is sent to. Never a value.</summary>
public sealed record PackPageSecretDto(string Name, string? Description, PackSecretProvider ProvidedBy, IReadOnlyList<string> Hosts);

/// <summary>
/// FR-626: what a draft still needs before it can run and be published, as sentences (<c>missing</c>, empty when it is
/// complete): no pipelines, pipelines or rules with problems, secrets with no value or unconfirmed hosts.
/// </summary>
public sealed record PackDraftStatusDto(bool CanRun, bool Complete, IReadOnlyList<string> Missing);

/// <summary>
/// FR-626 (1.1.0): the Pack page (<c>GET /api/engine-projects/{id}/pack/summary</c>), for any pack, from its current
/// content: <c>source</c> (FR-624), the title and <c>purpose</c> (the listing's summary, or the official pack's),
/// <c>version</c> (the pack row's token for <c>discard-changes</c>; <c>null</c> while following an official pack), the
/// pipelines with their graphs, agents as role cards, gates, inputs (templates marked <c>input</c> or project-wide) and
/// every artefact template, rules in words, tools, the <c>hosts</c> the pack reaches (tools and data sources), secrets,
/// FR-622's <c>builtIns</c> (the locked parts an official pack and its copy keep), <c>copy</c> (FR-624's banner, for a
/// copy) and <c>draft</c> (what is missing, for a pack of the project's own or a copy; <c>null</c> for an official pack).
/// The publisher's listing preview uses the same parts.
/// </summary>
public sealed record PackPageDto(
    PackSourceDto Source,
    string Title,
    string? Purpose,
    uint? Version,
    IReadOnlyList<PackPagePipelineDto> Pipelines,
    IReadOnlyList<PackRoleCardDto> Agents,
    IReadOnlyList<PackPageGateDto> Gates,
    IReadOnlyList<PackPageArtifactDto> Inputs,
    IReadOnlyList<PackPageArtifactDto> Artifacts,
    IReadOnlyList<PackPageRuleDto> Rules,
    IReadOnlyList<PackPageToolDto> Tools,
    IReadOnlyList<string> Hosts,
    IReadOnlyList<PackPageSecretDto> Secrets,
    IReadOnlyList<PackBuiltInDto> BuiltIns,
    PackCopyDto? Copy,
    PackDraftStatusDto? Draft);

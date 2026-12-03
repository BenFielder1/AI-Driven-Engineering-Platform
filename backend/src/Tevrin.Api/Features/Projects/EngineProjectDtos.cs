using System.ComponentModel.DataAnnotations;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-440, §5 <c>packs</c>: the pack an engine or app project runs. <c>kind</c> is <c>official</c> (one of the packs Tevrin
/// ships; <c>slug</c> is its id, e.g. <c>coach</c>) or <c>user</c> (PR 3).
/// </summary>
public sealed record ProjectPackDto(Guid Id, PackKind Kind, string? Slug, string Title);

/// <summary>
/// FR-441: where a new engine project's pack comes from. <c>official</c> with <c>packId</c> (e.g. <c>coach</c>) binds the
/// project to that official pack. <c>blank</c> and <c>import</c> come with user packs (PR 3): until then they are 400
/// <c>VALIDATION</c>.
/// </summary>
public sealed record EngineProjectSourceRequest
{
    [Required]
    public required EngineProjectSource Type { get; init; }

    /// <summary>The official pack's id, for <c>type: official</c>.</summary>
    [MaxLength(EngineProjectRules.PackIdMaxLength)]
    public string? PackId { get; init; }
}

/// <summary>FR-441: a new engine project. It needs no idea and no repository; the creator becomes its Owner.</summary>
public sealed record CreateEngineProjectRequest
{
    [Required]
    [StringLength(EngineProjectRules.NameMaxLength, MinimumLength = 1)]
    public required string Name { get; init; }

    [MaxLength(EngineProjectRules.DescriptionMaxLength)]
    public string? Description { get; init; }

    [Required]
    public required EngineProjectSourceRequest Source { get; init; }
}

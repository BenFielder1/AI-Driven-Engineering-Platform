using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Domain.Entities;

/// <summary>§4.103 (1.0.0, PR 3): column sizes shared by a user pack's components (keys, titles, limits enforced in code).</summary>
public static class PackComponentLimits
{
    /// <summary>A component key: <c>^[a-z][a-z0-9_-]{1,39}$</c> (§4.103), so at most 40 characters.</summary>
    public const int KeyMaxLength = 40;

    public const int TitleMaxLength = 200;

    /// <summary>§4.103: a prompt is at most 60,000 characters.</summary>
    public const int PromptMaxLength = PackLimits.MaxPromptCharacters;

    public const int ModelMaxLength = 200;

    public const int SecretNameMaxLength = 64;

    public const int HttpMethodMaxLength = 10;

    public const int UrlMaxLength = 2_000;

    /// <summary>A published version, <c>x.y.z</c> (three numeric parts, §4.104).</summary>
    public const int VersionMaxLength = 50;

    /// <summary>Lowercase hex SHA-256.</summary>
    public const int ContentHashLength = 64;
}

/// <summary>FR-453, §5 <c>pack_agents</c>: an agent of a user pack.</summary>
public sealed class PackAgent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>Markdown with the engine's placeholders (≤ 60,000 characters, §4.103).</summary>
    public string Prompt { get; set; } = string.Empty;

    /// <summary>FR-453: raised by one each time a changed prompt is saved.</summary>
    public int PromptVersion { get; set; } = 1;

    public string? Model { get; set; }

    /// <summary>FR-609 (1.1.0): the provider of the agent's LLM choice (with <see cref="Model"/>), or <c>null</c>: the
    /// project default, or a model saved before 1.1.0 (matched to a provider by the catalog when shown and run).</summary>
    public Tevrin.Engine.Domain.Entities.LlmProvider? Provider { get; set; }

    /// <summary>Keys of the pack's tools the agent may call (<c>jsonb</c> array).</summary>
    public IReadOnlyList<string> Tools { get; set; } = [];

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>, FR-452).</summary>
    public uint RowVersion { get; set; }
}

/// <summary>FR-454, §5 <c>pack_artifact_templates</c>: an artefact template of a user pack.</summary>
public sealed class PackArtifactTemplate
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public UserPackArtifactFormat Format { get; set; }

    /// <summary>JSON Schema (draft 2020-12) for <see cref="UserPackArtifactFormat.Json"/> (<c>jsonb</c>, ≤ 100 KB, §4.103).</summary>
    public string? Schema { get; set; }

    /// <summary>For <see cref="UserPackArtifactFormat.Markdown"/>: the skeleton the producing agent receives.</summary>
    public string? Skeleton { get; set; }

    public ArtifactApproval Approval { get; set; }

    public CascadeMode Cascade { get; set; }

    public bool Input { get; set; }

    public ArtifactScope Scope { get; set; }

    public uint RowVersion { get; set; }
}

/// <summary>FR-455, §5 <c>pack_tools</c>: an HTTP tool of a user pack.</summary>
public sealed class PackTool
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>The text the model sees.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>The input JSON Schema (<c>jsonb</c>).</summary>
    public string InputSchema { get; set; } = "{}";

    /// <summary>HTTP method, upper case (e.g. <c>GET</c>).</summary>
    public string Method { get; set; } = "GET";

    /// <summary>The URL template.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Header name → value template, which may name the pack's secrets (<c>jsonb</c> object).</summary>
    public IReadOnlyDictionary<string, string> Headers { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public ToolTier Tier { get; set; } = ToolTier.Read;

    public uint RowVersion { get; set; }
}

/// <summary>§4.122: who supplies a pack secret's value (wire values <c>publisher</c>, <c>either</c>, <c>consumer</c>).</summary>
public enum PackSecretProvider
{
    Publisher = 0,
    Either = 1,
    Consumer = 2,
}

/// <summary>
/// FR-455, §5 <c>pack_secrets</c>: a named secret of a user pack. The value is Data Protection ciphertext (as other secrets,
/// through <c>ISecretProtectors</c>), never returned and never in snapshots or exports; only its last 4 characters are shown.
/// </summary>
public sealed class PackSecret
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public PackSecretProvider ProvidedBy { get; set; } = PackSecretProvider.Publisher;

    /// <summary>Data Protection ciphertext of the value; <c>null</c> until an Owner sets it.</summary>
    public string? ValueEncrypted { get; set; }

    public string? Last4 { get; set; }

    /// <summary>FR-455, §4.122 (M91): the hosts an Owner confirmed the value may be sent to (normalised: lower-case, no
    /// trailing dot). Setting a value confirms the hosts of the tools using it then.</summary>
    public IReadOnlyList<string> ConfirmedHosts { get; set; } = [];

    /// <summary>Who last changed the secret; <c>null</c> once that user is deleted.</summary>
    public Guid? UpdatedBy { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// FR-513, FR-514, §5 <c>pack_rules</c> (1.0.0, PR 4): a rule of a user pack: a check (and from M95 a computation or a data
/// source). <see cref="Definition"/> is the rule's JSON (its <c>inputs</c> and <c>checks</c>); <see cref="Examples"/> are its
/// tests (<c>[{ name, inputs, findings }]</c>), not behaviour, so they stay out of the snapshot and its hash (§4.104).
/// </summary>
public sealed class PackRule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Key { get; set; } = string.Empty;

    public UserPackRuleType Type { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>The rule's definition (<c>jsonb</c> object, at most 64 KB as text).</summary>
    public string Definition { get; set; } = "{}";

    /// <summary>The rule's examples (<c>jsonb</c> array, at most 20).</summary>
    public string Examples { get; set; } = "[]";

    public uint RowVersion { get; set; }
}

/// <summary>FR-458, §5 <c>pack_flows</c>: a reusable arrangement of agents.</summary>
public sealed class PackFlow
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public UserPackFlowKind Kind { get; set; }

    /// <summary>The kind's settings (<c>jsonb</c>; its shape depends on <see cref="Kind"/>).</summary>
    public string Config { get; set; } = "{}";

    public uint RowVersion { get; set; }
}

/// <summary>FR-459, §5 <c>pack_pipelines</c>: a pipeline of a user pack, as a canvas document or YAML text.</summary>
public sealed class PackPipeline
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public UserPackPipelineMode Mode { get; set; }

    /// <summary>The canvas document (§4.106; <c>jsonb</c>, ≤ 500 KB) in <see cref="UserPackPipelineMode.Canvas"/> mode.</summary>
    public string? Canvas { get; set; }

    /// <summary>The YAML text in <see cref="UserPackPipelineMode.Yaml"/> mode.</summary>
    public string? Yaml { get; set; }

    public uint RowVersion { get; set; }
}

/// <summary>§4.104: a pack version's state (wire values <c>draft</c>, <c>published</c>, <c>withdrawn</c>).</summary>
public enum PackVersionState
{
    Draft = 0,
    Published = 1,
    Withdrawn = 2,
}

/// <summary>
/// FR-463, §4.104, §5 <c>pack_versions</c>: an immutable snapshot of a pack's behaviour (only <see cref="State"/> changes after
/// insert). A draft has no <see cref="Version"/> and is stored once per <see cref="ContentHash"/>; a published version always
/// has its own row.
/// </summary>
public sealed class PackVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PackId { get; set; }

    public PackVersionState State { get; set; }

    /// <summary><c>x.y.z</c> once published; <c>null</c> for a draft.</summary>
    public string? Version { get; set; }

    /// <summary>Lowercase hex SHA-256 of the canonical snapshot (§4.104).</summary>
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>
    /// The canonical snapshot (<c>jsonb</c>). PostgreSQL keeps its meaning, not its bytes: re-canonicalise it when read
    /// (as <c>pipeline_definitions</c>, D-0.7.0-26) rather than hashing the stored text.
    /// </summary>
    public string Snapshot { get; set; } = "{}";

    public string? Notes { get; set; }

    public Guid? PublishedBy { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

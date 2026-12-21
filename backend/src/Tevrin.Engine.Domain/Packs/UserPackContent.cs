using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-452 (1.0.0): the components of a user pack, as plain values (the host maps its <c>pack_*</c> rows to this). It holds
/// no secret values: a tool's headers name secrets as <c>{{secret.NAME}}</c>, and <see cref="SecretNames"/> lists the
/// pack's secret names only (for the §4.103 count). <see cref="PackSnapshot"/> turns it into the hashed snapshot (§4.104).
/// </summary>
public sealed record UserPackContent
{
    public static UserPackContent Empty { get; } = new();

    public IReadOnlyList<UserPackAgent> Agents { get; init; } = [];

    public IReadOnlyList<UserPackArtifactTemplate> Artifacts { get; init; } = [];

    public IReadOnlyList<UserPackTool> Tools { get; init; } = [];

    /// <summary>FR-513 (PR 4): the pack's rules. Their examples aren't behaviour and aren't in the snapshot (§4.104).</summary>
    public IReadOnlyList<UserPackRule> Rules { get; init; } = [];

    public IReadOnlyList<UserPackFlow> Flows { get; init; } = [];

    public IReadOnlyList<UserPackPipeline> Pipelines { get; init; } = [];

    /// <summary>FR-455: the names of the pack's secrets (never their values). Counted against §4.103's limit; not in the
    /// snapshot.</summary>
    public IReadOnlyList<string> SecretNames { get; init; } = [];

    /// <summary>FR-522 (1.0.0, M101): the pack's secrets with their description and who provides each (never a value). They
    /// are in the snapshot, so a published version fixes them (§4.104).</summary>
    public IReadOnlyList<UserPackSecret> Secrets { get; init; } = [];
}

/// <summary>FR-522, §4.122 (1.0.0): who supplies a pack secret's value for a consumer's run (wire values <c>publisher</c>,
/// <c>either</c>, <c>consumer</c>). The publisher's own engine project always uses the publisher's value.</summary>
public enum UserPackSecretProvider
{
    /// <summary>The default: the publisher's value is used for every run.</summary>
    Publisher = 0,

    /// <summary>A consumer's value when they gave one, else the publisher's.</summary>
    Either = 1,

    /// <summary>A consumer must give their own; the publisher's value is used only in the publisher's own project.</summary>
    Consumer = 2,
}

/// <summary>FR-522: a pack secret as a snapshot holds it: its name, description and who provides it. Never its value.</summary>
public sealed record UserPackSecret(string Name, string? Description, UserPackSecretProvider ProvidedBy);

/// <summary>FR-453: an agent. <see cref="Prompt"/> is Markdown with the engine's placeholders; <see cref="Tools"/> are the
/// keys of the pack's tools it may call, in the author's order.</summary>
public sealed record UserPackAgent(
    string Key,
    string Title,
    string Description,
    string Prompt,
    int PromptVersion,
    string? Model,
    IReadOnlyList<string> Tools)
{
    /// <summary>FR-609 (1.1.0): the provider of the agent's LLM choice (with <see cref="Model"/>), or <c>null</c>: the
    /// project default, or (a model saved before 1.1.0) the catalog's provider of <see cref="Model"/>. Written to the
    /// snapshot and definitions only when set, so existing hashes don't change.</summary>
    public Entities.LlmProvider? Provider { get; init; }
}

/// <summary>FR-454: an artefact template's format. <see cref="Text"/> is new in 1.0.0 (the engine's own artefacts are
/// <c>json</c> or <c>markdown</c>).</summary>
public enum UserPackArtifactFormat
{
    Json = 0,
    Markdown = 1,
    Text = 2,
}

/// <summary>FR-454: an artefact template. <see cref="Schema"/> is JSON Schema text (for <c>json</c>), <see cref="Skeleton"/>
/// the Markdown skeleton the producing agent receives (for <c>markdown</c>).</summary>
public sealed record UserPackArtifactTemplate(
    string Key,
    string Title,
    UserPackArtifactFormat Format,
    string? Schema,
    string? Skeleton,
    ArtifactApproval Approval,
    CascadeMode Cascade,
    bool Input,
    ArtifactScope Scope);

/// <summary>
/// FR-455, §4.107: an HTTP tool. <see cref="InputSchema"/> is JSON Schema text, <see cref="Method"/> an HTTP method
/// (<c>GET</c>, <c>POST</c>, <c>PUT</c>, <c>PATCH</c>, <c>DELETE</c>), <see cref="Headers"/> static values that may contain
/// <c>{{secret.NAME}}</c>. No secret value is ever held here.
/// </summary>
public sealed partial record UserPackTool(
    string Key,
    string Title,
    string Description,
    string InputSchema,
    string Method,
    string Url,
    IReadOnlyDictionary<string, string> Headers,
    ToolTier Tier)
{
    /// <summary>§4.104: the secret names the headers reference (<c>{{secret.NAME}}</c>), distinct, in ordinal order.</summary>
    public IReadOnlyList<string> SecretNames =>
    [
        .. Headers.Values
            .SelectMany(v => SecretReference().Matches(v).Select(m => m.Groups["name"].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    [GeneratedRegex(@"\{\{secret\.(?<name>[A-Za-z_][A-Za-z0-9_]*)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex SecretReference();
}

/// <summary>FR-513 (PR 4): what a rule is.</summary>
public enum UserPackRuleType
{
    Check = 0,
    Compute = 1,
    Fetch = 2,

    /// <summary>FR-618 (1.1.0, §4.129): a template rule that writes a Markdown or text document.</summary>
    Render = 3,
}

/// <summary>FR-513 (PR 4): a rule. <see cref="Definition"/> is its JSON; <see cref="Examples"/> (JSON array text, or
/// <c>null</c>) are tests, not behaviour, and stay out of the hash (§4.104).</summary>
public sealed record UserPackRule(string Key, UserPackRuleType Type, string Title, string Definition, string? Examples = null);

/// <summary>FR-458: the kind of a communication flow (each compiles to its 0.8.0 construct, §4.105).</summary>
public enum UserPackFlowKind
{
    Conversation = 0,
    Debate = 1,
    Ensemble = 2,
    Map = 3,
    Variants = 4,
}

/// <summary>FR-458: a communication flow; <see cref="Config"/> is the kind's settings as JSON text.</summary>
public sealed record UserPackFlow(string Key, string Title, UserPackFlowKind Kind, string Config);

/// <summary>FR-459: how a pipeline is edited.</summary>
public enum UserPackPipelineMode
{
    Canvas = 0,
    Yaml = 1,
}

/// <summary>FR-459: a pipeline as stored: a canvas document (JSON text) in <c>canvas</c> mode, or YAML text in <c>yaml</c>
/// mode. The snapshot holds its compiled definition, not this text (§4.104: canvas positions aren't hashed).</summary>
public sealed record UserPackPipeline(string Key, string Title, UserPackPipelineMode Mode, string? Canvas, string? Yaml);

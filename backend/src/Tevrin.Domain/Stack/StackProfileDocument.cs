namespace Tevrin.Domain.Stack;

/// <summary>§4.27 layer status. Wire values: <c>inferred</c>, <c>user</c>, <c>none</c>, <c>fixed</c>, <c>unknown</c>, <c>conflict</c>, <c>unsupported</c>.</summary>
public enum StackProfileLayerStatus
{
    /// <summary>The agent found it, or the user confirmed it.</summary>
    Inferred = 0,

    /// <summary>Set by a user edit.</summary>
    User = 1,

    /// <summary>Evidence shows no such layer.</summary>
    None = 2,

    /// <summary>VCS, from the repository's host.</summary>
    Fixed = 3,

    /// <summary>Can't be determined: has a question. Blocks approval.</summary>
    Unknown = 4,

    /// <summary>Candidates disagree (the agent and the detector, or the detector's own matches). Blocks approval.</summary>
    Conflict = 5,

    /// <summary>The technology isn't in the catalog. Blocks approval unless the profile chooses No stack (<c>generalist</c>).</summary>
    Unsupported = 6,
}

/// <summary>§4.27 confidence: shown, never blocking. Wire values: <c>high</c>, <c>medium</c>, <c>low</c>.</summary>
public enum StackProfileConfidence
{
    High = 0,
    Medium = 1,
    Low = 2,
}

/// <summary>A cited piece of evidence: a repository path at the base commit and what it shows.</summary>
public sealed record StackProfileEvidence(string File, string Text);

/// <summary>A candidate of a <c>conflict</c> layer: the option (<c>none</c> for None), its path, who proposed it (<c>agent</c> or <c>detector</c>) and its evidence.</summary>
public sealed record StackProfileCandidate(string Option, string? Path, string Source, IReadOnlyList<StackProfileEvidence> Evidence);

/// <summary>
/// One layer of a profile (§4.27). <see cref="Option"/> is a catalog option id of the layer's choice, or <c>null</c> (for
/// <c>none</c>, <c>unknown</c>, <c>conflict</c> and <c>unsupported</c>). <see cref="Path"/> is the frontend or backend folder
/// (FR-119); <see cref="Mode"/> the data mode; <see cref="Technology"/> names what an <c>unsupported</c> layer found.
/// </summary>
public sealed record StackProfileLayer
{
    public string? Option { get; init; }

    public string? Path { get; init; }

    public string? Mode { get; init; }

    public required StackProfileLayerStatus Status { get; init; }

    public StackProfileConfidence? Confidence { get; init; }

    public string? Technology { get; init; }

    public IReadOnlyList<StackProfileEvidence> Evidence { get; init; } = [];

    public IReadOnlyList<StackProfileCandidate> Candidates { get; init; } = [];

    public static StackProfileLayer Unknown { get; } = new() { Status = StackProfileLayerStatus.Unknown };
}

/// <summary>The four layers of a profile; the Deployment layer is <see cref="StackProfileDocument.Hosts"/>.</summary>
public sealed record StackProfileLayers(StackProfileLayer Frontend, StackProfileLayer Backend, StackProfileLayer Data, StackProfileLayer Vcs)
{
    /// <summary>The layer named <paramref name="layer"/> (<see cref="StackProfile.Layers"/>).</summary>
    public StackProfileLayer Get(string layer) => layer switch
    {
        StackLayers.Frontend => Frontend,
        StackLayers.Backend => Backend,
        StackLayers.Data => Data,
        StackLayers.Vcs => Vcs,
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, null),
    };

    /// <summary>The layers with <paramref name="layer"/> replaced.</summary>
    public StackProfileLayers With(string layer, StackProfileLayer value) => layer switch
    {
        StackLayers.Frontend => this with { Frontend = value },
        StackLayers.Backend => this with { Backend = value },
        StackLayers.Data => this with { Data = value },
        StackLayers.Vcs => this with { Vcs = value },
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, null),
    };
}

/// <summary>
/// FR-184: the profile's hosts (option ids of the host choices, <c>null</c> = None), the local dev loop (<c>compose</c>,
/// <c>none</c>, or <c>null</c> for the default), the origin model, the parts in separate projects (§4.28), and which host
/// choices the detector found (<see cref="Detected"/>: <c>frontendHost</c>, <c>backendHost</c>, <c>databaseHost</c>).
/// </summary>
public sealed record StackProfileHosts
{
    public string? FrontendHost { get; init; }

    public string? BackendHost { get; init; }

    public string? DatabaseHost { get; init; }

    public string? Local { get; init; }

    public string? OriginModel { get; init; }

    public IReadOnlyList<string> SeparateParts { get; init; } = [];

    public IReadOnlyList<string> Detected { get; init; } = [];

    public static StackProfileHosts Empty { get; } = new();
}

/// <summary>A row of the repository structure table: a path, its role (<see cref="StackProfile.StructureRoles"/>) and a note.</summary>
public sealed record StackProfileStructureEntry(string Path, string Role, string Note);

/// <summary>A question for the user about a layer (<c>frontend</c>, <c>backend</c>, <c>data</c>, <c>vcs</c> or <c>hosts</c>).</summary>
public sealed record StackProfileQuestion(string Layer, string Text);

/// <summary>§4.27: the structured profile in the <c>tevrin-stack-profile</c> block.</summary>
public sealed record StackProfileDocument
{
    public int SchemaVersion { get; init; } = StackProfile.SchemaVersion;

    public string? BaseCommitSha { get; init; }

    /// <summary>FR-181: "Continue with No stack (general)": approve with no composition (FR-114's generalist behaviour).</summary>
    public bool Generalist { get; init; }

    public required StackProfileLayers Layers { get; init; }

    public StackProfileHosts Hosts { get; init; } = StackProfileHosts.Empty;

    public IReadOnlyList<StackProfileStructureEntry> Structure { get; init; } = [];

    public IReadOnlyList<StackProfileQuestion> Questions { get; init; } = [];

    /// <summary>FR-642–FR-645 (1.1.0): the Stack Advisor's recommendation, <c>null</c> (and not written) for an inferred profile.</summary>
    public StackProfileRecommendation? Recommendation { get; init; }
}

/// <summary>A parsed profile: the narrative Markdown around the block and the document.</summary>
public sealed record ParsedStackProfile(string Narrative, StackProfileDocument Document);

/// <summary>
/// What profile validation checks against: the catalog, the repository's VCS option (R5; <c>null</c> for a Local
/// repository), and the files at the base commit (<c>null</c>: unknown, so existence isn't checked).
/// </summary>
public sealed class StackProfileContext(StackCatalog catalog, string? repoVcs, IReadOnlySet<string>? baseFiles)
{
    private readonly Lazy<IReadOnlySet<string>?> _directories = new(() => baseFiles is null ? null : StackProfile.Directories(baseFiles));

    public StackCatalog Catalog { get; } = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public string? RepoVcs { get; } = repoVcs;

    public IReadOnlySet<string>? BaseFiles { get; } = baseFiles;

    /// <summary>Every folder at the base commit (from <see cref="BaseFiles"/>), with <c>.</c> for the root; <c>null</c> when unknown.</summary>
    public IReadOnlySet<string>? BaseDirectories => _directories.Value;
}

/// <summary>The outcome of approving a profile: the composition to pin, or none with <see cref="Generalist"/>.</summary>
public sealed record StackProfileApproval(StackComposition? Composition, bool Generalist);

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

/// <summary>
/// FR-180–FR-184, §4.27: the pure rules of the <c>stack_profile</c> artifact. Markdown: a narrative, then one fenced block tagged
/// <c>tevrin-stack-profile</c> holding the JSON document. <see cref="Parse"/> and <see cref="Render"/> round-trip it; a form
/// edit re-renders the block. <see cref="Validate"/> checks catalog options and FR-119 paths; <see cref="Reconcile"/> applies
/// the agent-versus-detector rule; <see cref="Approve"/> decides approval like <c>PUT /stack</c>.
/// </summary>
public static partial class StackProfile
{
    /// <summary>FR-326 (§4.77): the fence tag profiles are written with from 0.8.0 (<see cref="FenceTag"/>).</summary>
    public const string TevrinFenceTag = "tevrin-stack-profile";

    /// <summary>FR-369 (§4.85): the pre-0.8.0 fence tag. Stored profiles keep it, so it is read for good.</summary>
    public const string LegacyFenceTag = "aide-stack-profile";

    /// <summary>The fence tag <see cref="Render"/> writes and messages name. <see cref="Parse"/> reads both tags.</summary>
    public const string FenceTag = TevrinFenceTag;

    /// <summary>FR-326: every fence tag a profile block may open with.</summary>
    public static IReadOnlyList<string> FenceTags { get; } = [TevrinFenceTag, LegacyFenceTag];

    public const int SchemaVersion = 1;

    public const int MaxBlockLength = 200_000;

    public const int MaxEvidence = 10;

    public const int MaxStructure = 100;

    public const int MaxQuestions = 20;

    public const int MaxTextLength = 1_000;

    /// <summary>The profile's layers, in order.</summary>
    public static IReadOnlyList<string> Layers { get; } = [StackLayers.Frontend, StackLayers.Backend, StackLayers.Data, StackLayers.Vcs];

    /// <summary>The layers a question may be about (the four layers and <c>hosts</c>).</summary>
    public static IReadOnlyList<string> QuestionLayers { get; } = [.. Layers, "hosts"];

    /// <summary>§4.27 <c>structure</c> roles.</summary>
    public static IReadOnlyList<string> StructureRoles { get; } = ["frontend", "backend", "data", "migrations", "tests", "infra", "ci", "docs", "other"];

    /// <summary>The host keys of <see cref="StackProfileHosts.Detected"/>.</summary>
    public static IReadOnlyList<string> HostChoices { get; } = [StackChoices.FrontendHost, StackChoices.BackendHost, StackChoices.DatabaseHost];

    /// <summary>The parts of <see cref="StackProfileHosts.SeparateParts"/> (§4.28).</summary>
    public static IReadOnlyList<string> Parts { get; } = ["frontend", "backend", "database"];

    /// <summary>Candidate sources.</summary>
    public const string AgentSource = "agent";

    public const string DetectorSource = "detector";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = 16,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    // ---------------------------------------------------------------- statuses

    /// <summary>Whether a status blocks approval (§4.27): <c>unknown</c>, <c>conflict</c>, and <c>unsupported</c> unless <paramref name="generalist"/>.</summary>
    public static bool Blocks(StackProfileLayerStatus status, bool generalist) => status switch
    {
        StackProfileLayerStatus.Unknown or StackProfileLayerStatus.Conflict => true,
        StackProfileLayerStatus.Unsupported => !generalist,
        _ => false,
    };

    /// <summary>FR-181: the layers that block approval, in layer order.</summary>
    public static IReadOnlyList<string> Unresolved(StackProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. Layers.Where(l => Blocks(document.Layers.Get(l).Status, document.Generalist))];
    }

    /// <summary>FR-181 "Needs your input": the layers whose status is <c>unknown</c>, <c>conflict</c> or <c>unsupported</c>, in layer order (generalist or not).</summary>
    public static IReadOnlyList<string> NeedsInput(StackProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. Layers.Where(l => document.Layers.Get(l).Status is StackProfileLayerStatus.Unknown or StackProfileLayerStatus.Conflict or StackProfileLayerStatus.Unsupported)];
    }

    // ---------------------------------------------------------------- parse and render

    /// <summary>
    /// The narrative and document of a <c>stack_profile</c>'s Markdown. <c>VALIDATION</c> (details <c>"field: message"</c>)
    /// when there isn't exactly one <c>tevrin-stack-profile</c> block, or its JSON isn't a profile.
    /// </summary>
    public static Result<ParsedStackProfile> Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var opens = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsOpeningFence(lines[i]))
            {
                opens.Add(i);
            }
        }

        if (opens.Count != 1)
        {
            return Invalid<ParsedStackProfile>("content", opens.Count == 0
                ? $"needs a fenced ```{FenceTag} block holding the profile."
                : $"must have exactly one ```{FenceTag} block, not {opens.Count}.");
        }

        var open = opens[0];
        var close = -1;
        for (var i = open + 1; i < lines.Length; i++)
        {
            if (lines[i].Trim() == "```")
            {
                close = i;
                break;
            }
        }

        if (close < 0)
        {
            return Invalid<ParsedStackProfile>("content", $"the ```{FenceTag} block isn't closed.");
        }

        var block = string.Join('\n', lines[(open + 1)..close]);
        if (block.Length > MaxBlockLength)
        {
            return Invalid<ParsedStackProfile>("content", $"the profile block may be at most {MaxBlockLength} characters.");
        }

        var before = string.Join('\n', lines[..open]).Trim();
        var after = string.Join('\n', lines[(close + 1)..]).Trim();
        var narrative = after.Length == 0 ? before : before.Length == 0 ? after : $"{before}\n\n{after}";

        var document = FromJson(block);
        return document.IsSuccess
            ? Result.Success(new ParsedStackProfile(narrative, document.Value))
            : Result.Failure<ParsedStackProfile>(document.Error!);
    }

    /// <summary>The document of <paramref name="json"/> (the block's content). <c>VALIDATION</c> on malformed JSON or a malformed shape.</summary>
    public static Result<StackProfileDocument> FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        RawDocument? raw;
        try
        {
            raw = JsonSerializer.Deserialize<RawDocument>(json, Json);
        }
        catch (JsonException ex)
        {
            return Invalid<StackProfileDocument>("profile", $"isn't valid JSON ({ex.Message.Split('.')[0]}).");
        }

        if (raw is null)
        {
            return Invalid<StackProfileDocument>("profile", "must be a JSON object.");
        }

        var errors = new List<StackInputError>();
        var document = ToDocument(raw, errors);
        return errors.Count > 0
            ? Result.Failure<StackProfileDocument>(ValidationError(errors))
            : Result.Success(document!);
    }

    /// <summary>
    /// The Markdown of a profile: <paramref name="narrative"/> (trimmed; omitted when blank), a blank line, then the fenced
    /// block. <c>Parse(Render(n, d))</c> gives back <c>n</c> trimmed and <c>d</c>; rendering again gives the same text.
    /// </summary>
    public static string Render(string? narrative, StackProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(narrative))
        {
            sb.Append(narrative.ReplaceLineEndings("\n").Trim()).Append("\n\n");
        }

        sb.Append("```").Append(FenceTag).Append('\n').Append(ToJson(document)).Append("\n```\n");
        return sb.ToString();
    }

    /// <summary>The document as the block's JSON (indented, field order as in §4.27).</summary>
    public static string ToJson(StackProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(ToRaw(document), Json).ReplaceLineEndings("\n");
    }

    private static bool IsOpeningFence(string line)
    {
        var trimmed = line.Trim();
        return trimmed.StartsWith("```", StringComparison.Ordinal) && FenceTags.Contains(trimmed[3..].Trim(), StringComparer.Ordinal);
    }

    // ---------------------------------------------------------------- validation

    /// <summary>
    /// FR-180, FR-183: what's wrong with <paramref name="document"/> (empty when valid), each <c>"field: message"</c>: options
    /// that aren't catalog options of their choice, statuses without what they need (an option, candidates, a question),
    /// FR-119 paths, layer paths that aren't folders at the base commit and cited files that don't exist there (when the
    /// base is known), and the VCS fixed to the repository's host (R5).
    /// </summary>
    public static IReadOnlyList<StackInputError> Validate(StackProfileDocument document, StackProfileContext context)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);
        var errors = new List<StackInputError>();
        if (document.SchemaVersion != SchemaVersion)
        {
            errors.Add(new StackInputError("schemaVersion", $"must be {SchemaVersion}."));
        }

        var catalog = context.Catalog;
        var paths = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var layer in Layers)
        {
            var value = document.Layers.Get(layer);
            var field = $"layers.{layer}";
            var choice = catalog.Choice(layer);
            CheckLayer(document, layer, value, field, choice, context, errors, paths);
        }

        if (paths.GetValueOrDefault(StackLayers.Frontend) is { } fe && paths.GetValueOrDefault(StackLayers.Backend) is { } be)
        {
            errors.AddRange(StackPaths.Check(fe, be).Select(e => e with { Field = $"layers.{e.Field}" }));
        }

        CheckHosts(document.Hosts, catalog, errors);
        CheckStructure(document.Structure, context, errors);
        CheckQuestions(document.Questions, errors);
        return errors;
    }

    /// <summary>As <see cref="Validate"/>, as a <c>VALIDATION</c> error, or success.</summary>
    public static Result Check(StackProfileDocument document, StackProfileContext context)
    {
        var errors = Validate(document, context);
        return errors.Count == 0 ? Result.Success() : Result.Failure(ValidationError(errors));
    }

    private static void CheckLayer(
        StackProfileDocument document,
        string layer,
        StackProfileLayer value,
        string field,
        StackChoice choice,
        StackProfileContext context,
        List<StackInputError> errors,
        Dictionary<string, string?> paths)
    {
        if (value.Option is { } option && (option == StackIds.None || choice.Find(option) is null))
        {
            errors.Add(new StackInputError($"{field}.option", option == StackIds.None
                ? "use status 'none' (with no option) for a layer that isn't there."
                : $"'{option}' is not an option of {choice.Name} ({string.Join(", ", choice.Options.Where(o => o.Id != StackIds.None).Select(o => o.Id))}). Mark the layer 'unsupported' instead."));
        }

        var isVcs = layer == StackLayers.Vcs;
        switch (value.Status)
        {
            case StackProfileLayerStatus.Inferred or StackProfileLayerStatus.User when value.Option is null:
                errors.Add(new StackInputError($"{field}.option", $"is required when the status is {value.Status.ToWire()}."));
                break;
            case StackProfileLayerStatus.Fixed when !isVcs:
                errors.Add(new StackInputError($"{field}.status", "can be 'fixed' only for the VCS layer."));
                break;
            case StackProfileLayerStatus.None when isVcs:
                errors.Add(new StackInputError($"{field}.status", "the VCS layer can't be none."));
                break;
            case StackProfileLayerStatus.None or StackProfileLayerStatus.Unknown or StackProfileLayerStatus.Conflict or StackProfileLayerStatus.Unsupported when value.Option is not null:
                errors.Add(new StackInputError($"{field}.option", $"must be null when the status is {value.Status.ToWire()}."));
                break;
            case StackProfileLayerStatus.Unknown when !document.Questions.Any(q => q.Layer == layer):
                errors.Add(new StackInputError($"{field}.status", "an unknown layer needs a question in 'questions'."));
                break;
            case StackProfileLayerStatus.Conflict when value.Candidates.Count < 2:
                errors.Add(new StackInputError($"{field}.candidates", "a conflict needs at least two candidates."));
                break;
            default:
                break;
        }

        if (isVcs && value.Status is not StackProfileLayerStatus.Fixed)
        {
            errors.Add(new StackInputError($"{field}.status", "the VCS layer is 'fixed' to the repository's host."));
        }

        if (isVcs && context.RepoVcs is { } repoVcs && value.Option is { } vcs && vcs != repoVcs)
        {
            errors.Add(new StackInputError($"{field}.option", $"must be '{repoVcs}' (the repository's host)."));
        }

        foreach (var (candidate, i) in value.Candidates.Select((c, i) => (c, i)))
        {
            if (candidate.Option != StackIds.None && choice.Find(candidate.Option) is null)
            {
                errors.Add(new StackInputError($"{field}.candidates[{i}].option", $"'{candidate.Option}' is not an option of {choice.Name}."));
            }

            if (candidate.Source is not (AgentSource or DetectorSource))
            {
                errors.Add(new StackInputError($"{field}.candidates[{i}].source", $"must be '{AgentSource}' or '{DetectorSource}'."));
            }
        }

        if (layer is StackLayers.Frontend or StackLayers.Backend)
        {
            if (value.Path is { } path)
            {
                var normalised = StackCompatibility.NormalisePath(path, out var pathError);
                if (normalised is null)
                {
                    errors.Add(new StackInputError($"{field}.path", pathError!));
                }
                else if (context.BaseDirectories is { } dirs && !dirs.Contains(normalised))
                {
                    errors.Add(new StackInputError($"{field}.path", $"'{normalised}' is not a folder at the base commit."));
                }
                else if (value.Option is not null)
                {
                    paths[layer] = normalised;
                }
            }
        }
        else if (value.Path is not null)
        {
            errors.Add(new StackInputError($"{field}.path", "only the frontend and backend layers have a path."));
        }

        if (value.Mode is not null && layer != StackLayers.Data)
        {
            errors.Add(new StackInputError($"{field}.mode", "only the data layer has a mode."));
        }

        if (value.Technology is { Length: > MaxTextLength })
        {
            errors.Add(new StackInputError($"{field}.technology", $"may be at most {MaxTextLength} characters."));
        }

        CheckEvidence(value.Evidence, $"{field}.evidence", context, errors);
        foreach (var (candidate, i) in value.Candidates.Select((c, i) => (c, i)))
        {
            CheckEvidence(candidate.Evidence, $"{field}.candidates[{i}].evidence", context, errors);
        }
    }

    private static void CheckEvidence(IReadOnlyList<StackProfileEvidence> evidence, string field, StackProfileContext context, List<StackInputError> errors)
    {
        if (evidence.Count > MaxEvidence)
        {
            errors.Add(new StackInputError(field, $"may cite at most {MaxEvidence} files."));
        }

        foreach (var (item, i) in evidence.Select((e, i) => (e, i)))
        {
            var normalised = StackCompatibility.NormalisePath(item.File, out var pathError);
            if (normalised is null || normalised == StackPaths.Root)
            {
                errors.Add(new StackInputError($"{field}[{i}].file", pathError ?? "must name a file or folder."));
            }
            else if (!ExistsAtBase(normalised, context))
            {
                errors.Add(new StackInputError($"{field}[{i}].file", $"'{normalised}' doesn't exist at the base commit."));
            }

            if (item.Text.Length > MaxTextLength)
            {
                errors.Add(new StackInputError($"{field}[{i}].text", $"may be at most {MaxTextLength} characters."));
            }
        }
    }

    private static void CheckHosts(StackProfileHosts hosts, StackCatalog catalog, List<StackInputError> errors)
    {
        void Option(string choiceId, string? value, string field)
        {
            if (value is not null && catalog.Choice(choiceId).Find(value) is null)
            {
                var choice = catalog.Choice(choiceId);
                errors.Add(new StackInputError($"hosts.{field}", $"'{value}' is not an option of {choice.Name} ({string.Join(", ", choice.Options.Select(o => o.Id))})."));
            }
        }

        Option(StackChoices.FrontendHost, hosts.FrontendHost, "frontendHost");
        Option(StackChoices.BackendHost, hosts.BackendHost, "backendHost");
        Option(StackChoices.DatabaseHost, hosts.DatabaseHost, "databaseHost");
        Option(StackChoices.Local, hosts.Local, "local");
        Option(StackChoices.OriginModel, hosts.OriginModel, "originModel");
        foreach (var part in hosts.SeparateParts.Where(p => !Parts.Contains(p)))
        {
            errors.Add(new StackInputError("hosts.separateParts", $"'{part}' is not a part ({string.Join(", ", Parts)})."));
        }

        if (hosts.SeparateParts.Distinct(StringComparer.Ordinal).Count() != hosts.SeparateParts.Count)
        {
            errors.Add(new StackInputError("hosts.separateParts", "lists a part twice."));
        }

        foreach (var detected in hosts.Detected.Where(d => !HostChoices.Contains(d)))
        {
            errors.Add(new StackInputError("hosts.detected", $"'{detected}' is not a host choice ({string.Join(", ", HostChoices)})."));
        }
    }

    private static void CheckStructure(IReadOnlyList<StackProfileStructureEntry> structure, StackProfileContext context, List<StackInputError> errors)
    {
        if (structure.Count > MaxStructure)
        {
            errors.Add(new StackInputError("structure", $"may have at most {MaxStructure} rows."));
        }

        foreach (var (row, i) in structure.Select((r, i) => (r, i)))
        {
            var normalised = StackCompatibility.NormalisePath(row.Path, out var pathError);
            if (normalised is null)
            {
                errors.Add(new StackInputError($"structure[{i}].path", pathError!));
            }
            else if (!ExistsAtBase(normalised, context))
            {
                errors.Add(new StackInputError($"structure[{i}].path", $"'{normalised}' doesn't exist at the base commit."));
            }

            if (!StructureRoles.Contains(row.Role))
            {
                errors.Add(new StackInputError($"structure[{i}].role", $"must be one of {string.Join(", ", StructureRoles)}."));
            }

            if (row.Note.Length > MaxTextLength)
            {
                errors.Add(new StackInputError($"structure[{i}].note", $"may be at most {MaxTextLength} characters."));
            }
        }
    }

    private static void CheckQuestions(IReadOnlyList<StackProfileQuestion> questions, List<StackInputError> errors)
    {
        if (questions.Count > MaxQuestions)
        {
            errors.Add(new StackInputError("questions", $"may have at most {MaxQuestions} questions."));
        }

        foreach (var (question, i) in questions.Select((q, i) => (q, i)))
        {
            if (!QuestionLayers.Contains(question.Layer))
            {
                errors.Add(new StackInputError($"questions[{i}].layer", $"must be one of {string.Join(", ", QuestionLayers)}."));
            }

            if (string.IsNullOrWhiteSpace(question.Text) || question.Text.Length > MaxTextLength)
            {
                errors.Add(new StackInputError($"questions[{i}].text", $"must be 1 to {MaxTextLength} characters."));
            }
        }
    }

    private static bool ExistsAtBase(string path, StackProfileContext context) =>
        context.BaseFiles is not { } files
        || path == StackPaths.Root
        || files.Contains(path)
        || context.BaseDirectories!.Contains(path);

    /// <summary>Every folder of <paramref name="files"/> (normalised, <c>/</c>-separated), with <c>.</c> for the root.</summary>
    public static IReadOnlySet<string> Directories(IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StackPaths.Root };
        foreach (var file in files)
        {
            var path = file.Replace('\\', '/').Trim('/');
            for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
            {
                if (!dirs.Add(path[..slash]))
                {
                    break;
                }
            }
        }

        return dirs;
    }
}

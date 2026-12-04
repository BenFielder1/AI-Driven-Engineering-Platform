using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>FR-452, §4.103: the kinds of component a user pack holds (each with its own keys and count limit).</summary>
public enum PackComponentKind
{
    Agent = 0,
    ArtifactTemplate = 1,
    Tool = 2,
    Rule = 3,
    Flow = 4,
    Pipeline = 5,
}

/// <summary>
/// FR-452, §4.103 (1.0.0): component keys and pack slugs. Pure: whether a slug is taken by another pack is the host's
/// (case-insensitive, unique) lookup; this class only answers the format and the reserved words.
/// </summary>
public static partial class PackKeys
{
    /// <summary>§4.103: slugs no user pack may take (the official packs and the host's own words).</summary>
    public static IReadOnlyList<string> ReservedSlugs { get; } =
    [
        "sdlc", "coach", "careers", "studio", "forecasting", "markets", "tevrin", "engine", "official", "admin", "api", "auth", "new",
    ];

    /// <summary>The request field a key error names.</summary>
    public const string KeyField = "key";

    /// <summary>The request field a slug error names.</summary>
    public const string SlugField = "slug";

    /// <summary>§4.103: an artefact template key is <c>^[a-z][a-z0-9_]{1,39}$</c> (it is an artefact key); every other
    /// component key is <c>^[a-z][a-z0-9-]{1,39}$</c>.</summary>
    public static bool IsValidKey(PackComponentKind kind, string? key) =>
        key is not null && (kind == PackComponentKind.ArtifactTemplate ? SnakeKey().IsMatch(key) : KebabKey().IsMatch(key));

    /// <summary><c>null</c> when <paramref name="key"/> is a valid key of <paramref name="kind"/>, else a <c>VALIDATION</c>
    /// error on <see cref="KeyField"/>.</summary>
    public static DomainError? CheckKey(PackComponentKind kind, string? key)
    {
        if (IsValidKey(kind, key))
        {
            return null;
        }

        var shape = kind == PackComponentKind.ArtifactTemplate
            ? "lower-case letters, digits and underscores"
            : "lower-case letters, digits and hyphens";
        return new DomainError(
            EngineErrorCodes.Validation,
            $"A key is 2–40 characters of {shape}, starting with a letter.")
        { Field = KeyField };
    }

    /// <summary>§4.103: <c>^[a-z][a-z0-9-]{2,39}$</c>, no <c>--</c>, not ending in <c>-</c>.</summary>
    public static bool IsValidSlugFormat(string? slug) =>
        slug is not null
        && SlugPattern().IsMatch(slug)
        && !slug.Contains("--", StringComparison.Ordinal)
        && !slug.EndsWith('-');

    /// <summary>§4.103: a reserved slug (compared case-insensitively).</summary>
    public static bool IsReservedSlug(string? slug) =>
        slug is not null && ReservedSlugs.Contains(slug, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// §4.103's table: <c>null</c> when <paramref name="slug"/> may be used (subject to the host's uniqueness check); a
    /// <c>VALIDATION</c> error (on <see cref="SlugField"/>) when its format is wrong; <c>PACK_SLUG_TAKEN</c> when reserved.
    /// </summary>
    public static DomainError? CheckSlug(string? slug)
    {
        if (!IsValidSlugFormat(slug))
        {
            return new DomainError(
                EngineErrorCodes.Validation,
                "A slug is 3–40 lower-case letters, digits and single hyphens, starting with a letter and not ending in a hyphen.")
            { Field = SlugField };
        }

        return IsReservedSlug(slug) ? SlugTaken() : null;
    }

    /// <summary>The <c>PACK_SLUG_TAKEN</c> error (also the host's answer when another pack has the slug).</summary>
    public static DomainError SlugTaken() =>
        new(EngineErrorCodes.PackSlugTaken, "That name is taken. Choose another.") { Field = SlugField };

    /// <summary>§4.105: a pipeline's id: its key in the builder (<paramref name="slug"/> <c>null</c>), and
    /// <c>&lt;slug&gt;.&lt;key&gt;</c> once published.</summary>
    public static string PipelineId(string? slug, string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return string.IsNullOrEmpty(slug) ? key : $"{slug}.{key}";
    }

    // \z, not $: $ also matches before a trailing newline.
    [GeneratedRegex(@"^[a-z][a-z0-9_]{1,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SnakeKey();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{1,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KebabKey();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{2,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}

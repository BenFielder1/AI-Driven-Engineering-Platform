using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>The slug a publish uses, and whether this publish sets it (the pack's first).</summary>
public sealed record PublishSlug(string Slug, bool IsFirstPublish);

/// <summary>
/// FR-479, §4.103, §4.104 (1.0.0): the pure rules of publishing a pack version. The host locks the pack, compiles its draft
/// (<c>UserPackCompilation.CanPublish</c>) and checks the slug's uniqueness; these rules decide the rest:
/// <list type="bullet">
/// <item><see cref="ChooseSlug"/>: the first publish names the slug (§4.103's format and reserved words); after it the
/// slug never changes (a different one is 400 <c>VALIDATION</c>).</item>
/// <item><see cref="CheckNotes"/>: release notes are optional Markdown of at most 10,000 characters.</item>
/// <item><see cref="CheckChanged"/>: the content hash must differ from the latest published version's (409
/// <c>CONFLICT</c>).</item>
/// <item><see cref="BlockingSecrets"/>: a secret the pack uses with no publisher value blocks the publish unless it is
/// <c>consumer</c>-provided (a consumer brings their own, FR-522).</item>
/// </list>
/// The version number's own rules are <see cref="PackVersionNumber"/>.
/// </summary>
public static class PackPublishRules
{
    /// <summary>The longest release notes.</summary>
    public const int NotesMaxLength = 10_000;

    public const string NotesField = "notes";

    /// <summary>
    /// The slug of this publish: on the first (<paramref name="currentSlug"/> <c>null</c>) <paramref name="requested"/> is
    /// required and checked by <see cref="PackKeys.CheckSlug"/> (400 <c>VALIDATION</c>, 409 <c>PACK_SLUG_TAKEN</c> when
    /// reserved); later the request may omit it or repeat it, and any other value is 400 <c>VALIDATION</c> (FR-479).
    /// </summary>
    public static Result<PublishSlug> ChooseSlug(string? currentSlug, string? requested)
    {
        var wanted = string.IsNullOrWhiteSpace(requested) ? null : requested.Trim();
        if (currentSlug is not null)
        {
            return wanted is null || string.Equals(wanted, currentSlug, StringComparison.Ordinal)
                ? Result.Success(new PublishSlug(currentSlug, false))
                : Result.Failure<PublishSlug>(new DomainError(
                    EngineErrorCodes.Validation,
                    $"The pack's slug is '{currentSlug}' and can't change after the first publish.")
                { Field = PackKeys.SlugField });
        }

        if (wanted is null)
        {
            return Result.Failure<PublishSlug>(new DomainError(
                EngineErrorCodes.Validation,
                "Choose the pack's slug: it names the pack in the marketplace and its scope, and can't change later.")
            { Field = PackKeys.SlugField });
        }

        return PackKeys.CheckSlug(wanted) is { } invalid
            ? Result.Failure<PublishSlug>(invalid)
            : Result.Success(new PublishSlug(wanted, true));
    }

    /// <summary>Release notes trimmed (<c>null</c> when blank), or 400 <c>VALIDATION</c> on <see cref="NotesField"/>.</summary>
    public static Result<string?> CheckNotes(string? notes)
    {
        var trimmed = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmed is { Length: > NotesMaxLength })
        {
            return Result.Failure<string?>(new DomainError(EngineErrorCodes.Validation, "Use at most 10,000 characters.") { Field = NotesField });
        }

        return UserPackEdits.CheckText((NotesField, trimmed)) is { } nul ? Result.Failure<string?>(nul) : Result.Success(trimmed);
    }

    /// <summary>
    /// FR-479: 409 <c>CONFLICT</c> when <paramref name="contentHash"/> equals the latest published version's
    /// (<paramref name="latestHash"/>, <paramref name="latestVersion"/>): nothing changed since. <c>null</c> otherwise.
    /// </summary>
    public static DomainError? CheckChanged(string contentHash, string? latestHash, string? latestVersion)
    {
        ArgumentNullException.ThrowIfNull(contentHash);
        return latestHash is not null && string.Equals(contentHash, latestHash, StringComparison.Ordinal)
            ? new DomainError(EngineErrorCodes.Conflict, $"Nothing has changed since version {latestVersion}. Change the pack before publishing again.")
            : null;
    }

    /// <summary>
    /// FR-467, FR-522: of <paramref name="missing"/> (secrets the pack's tools and data sources use that have no publisher
    /// value), the ones that block a publish: all but the <see cref="UserPackSecretProvider.Consumer"/> ones, which a
    /// consumer provides. A secret with no stored row is the publisher's. Sorted.
    /// </summary>
    public static IReadOnlyList<string> BlockingSecrets(IEnumerable<string> missing, IReadOnlyDictionary<string, UserPackSecretProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(providers);
        return [.. missing
            .Where(name => providers.GetValueOrDefault(name, UserPackSecretProvider.Publisher) != UserPackSecretProvider.Consumer)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }
}

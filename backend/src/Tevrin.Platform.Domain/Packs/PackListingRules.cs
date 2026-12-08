using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>A listing's checked text: the summary and description trimmed, the tags trimmed, lower-cased and distinct.</summary>
public sealed record PackListingText(string Summary, string Description, IReadOnlyList<string> Tags);

/// <summary>
/// FR-480, FR-481 (1.0.0): the pure rules of a pack's listing. An Owner edits the visibility, the summary (at most 160
/// characters), the Markdown description (at most 10,000) and up to 5 tags, and sets it <c>listed</c> or <c>unlisted</c>.
/// <c>withdrawn</c> is reached only by withdrawing the pack, and left only by restoring it, which makes it
/// <c>unlisted</c> (the Owner lists it again when ready). A withdrawn listing can't be edited.
/// </summary>
public static partial class PackListingRules
{
    public const int SummaryMaxLength = 160;

    public const int DescriptionMaxLength = 10_000;

    public const int MaxTags = 5;

    /// <summary>The longest tag.</summary>
    public const int TagMaxLength = 30;

    /// <summary>
    /// FR-480: every problem with an Owner's edit, at once, as 400 <c>VALIDATION</c> with <c>"field: message"</c> details:
    /// <paramref name="requestsWithdrawn"/> (the edit asks for <c>withdrawn</c>), a summary or description over its limit,
    /// more than 5 tags or a tag that isn't 1–30 lower-case letters, digits and hyphens starting with a letter or digit.
    /// </summary>
    public static Result<PackListingText> Validate(string? summary, string? description, IReadOnlyList<string?>? tags, bool requestsWithdrawn)
    {
        var problems = new List<string>();
        if (requestsWithdrawn)
        {
            problems.Add("status: A listing is withdrawn by withdrawing the pack; choose listed or unlisted.");
        }

        var cleanSummary = summary?.Trim() ?? string.Empty;
        if (cleanSummary.Length > SummaryMaxLength)
        {
            problems.Add($"summary: Use at most {SummaryMaxLength} characters.");
        }
        else if (cleanSummary.Contains('\n', StringComparison.Ordinal) || cleanSummary.Contains('\r', StringComparison.Ordinal))
        {
            problems.Add("summary: A summary is one line.");
        }

        var cleanDescription = description?.Trim() ?? string.Empty;
        if (cleanDescription.Length > DescriptionMaxLength)
        {
            problems.Add("description: Use at most 10,000 characters.");
        }

        if (UserPackEdits.CheckText(("summary", cleanSummary), ("description", cleanDescription)) is { } nul)
        {
            problems.Add($"{nul.Field}: {nul.Message}");
        }

        var cleanTags = (tags ?? []).Select(t => (t ?? string.Empty).Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (cleanTags.Count > MaxTags)
        {
            problems.Add($"tags: Use at most {MaxTags} tags.");
        }

        if (cleanTags.FirstOrDefault(t => !TagPattern().IsMatch(t)) is { } bad)
        {
            problems.Add($"tags: '{bad}' isn't a tag: use 1–{TagMaxLength} lower-case letters, digits and hyphens, starting with a letter or digit.");
        }

        return problems.Count == 0
            ? Result.Success(new PackListingText(cleanSummary, cleanDescription, cleanTags))
            : Result.Failure<PackListingText>(new DomainError(EngineErrorCodes.Validation, "The listing is invalid.") { Details = problems });
    }

    /// <summary>FR-481: 409 <c>CONFLICT</c> when a withdrawn listing is edited (restore the pack first).</summary>
    public static DomainError? CheckEditable(bool isWithdrawn) =>
        isWithdrawn ? new DomainError(EngineErrorCodes.Conflict, "This pack is withdrawn. Restore it before editing its listing.") : null;

    /// <summary>FR-481: 409 <c>CONFLICT</c> unless the pack has a listing that isn't withdrawn yet (<paramref name="exists"/>:
    /// it was published).</summary>
    public static DomainError? CheckWithdraw(bool exists, bool isWithdrawn) =>
        !exists ? new DomainError(EngineErrorCodes.Conflict, "Nothing to withdraw: this pack hasn't been published.")
        : isWithdrawn ? new DomainError(EngineErrorCodes.Conflict, "This pack is already withdrawn.")
        : null;

    /// <summary>FR-481: 409 <c>CONFLICT</c> unless the pack is withdrawn.</summary>
    public static DomainError? CheckRestore(bool isWithdrawn) =>
        isWithdrawn ? null : new DomainError(EngineErrorCodes.Conflict, "This pack isn't withdrawn.");

    /// <summary>FR-481: 409 <c>CONFLICT</c> when the version is already withdrawn.</summary>
    public static DomainError? CheckWithdrawVersion(string version, bool isWithdrawn) =>
        isWithdrawn ? new DomainError(EngineErrorCodes.Conflict, $"Version {version} is already withdrawn.") : null;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,29}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();
}

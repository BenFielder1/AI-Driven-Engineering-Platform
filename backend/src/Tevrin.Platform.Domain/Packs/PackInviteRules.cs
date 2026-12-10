using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>
/// FR-482, §4.108 (1.0.0, M101): the pure rules of a pack's invite list. An Owner invites up to 200 email addresses; an
/// address is stored trimmed, as typed (it is compared case-insensitively, §4.108, so <c>Ana@Acme.test</c> and
/// <c>ana@acme.test</c> are one invite). Adding an address already on the list changes nothing.
/// </summary>
public static partial class PackInviteRules
{
    /// <summary>FR-482: the most addresses on one pack's invite list.</summary>
    public const int MaxInvites = 200;

    /// <summary>The longest address (the <c>users.email</c> column's limit).</summary>
    public const int EmailMaxLength = 256;

    /// <summary>The limit <c>LIMIT_EXCEEDED</c> names in <c>reason</c>.</summary>
    public const string Limit = "packInvites";

    /// <summary>
    /// FR-482: every problem with the sent addresses at once, as 400 <c>VALIDATION</c> with <c>"emails[i]: message"</c>
    /// details (none sent, more than <see cref="MaxInvites"/> sent, or one that isn't an address); otherwise the addresses
    /// trimmed, without case-insensitive repeats, in the order sent.
    /// </summary>
    public static Result<IReadOnlyList<string>> Normalize(IReadOnlyList<string?>? emails)
    {
        if (emails is null || emails.Count == 0)
        {
            return Result.Failure<IReadOnlyList<string>>(Invalid(["emails: Add at least one email address."]));
        }

        if (emails.Count > MaxInvites)
        {
            return Result.Failure<IReadOnlyList<string>>(Invalid([$"emails: Send at most {MaxInvites} addresses at once."]));
        }

        var problems = new List<string>();
        var clean = new List<string>();
        for (var i = 0; i < emails.Count; i++)
        {
            var email = emails[i]?.Trim() ?? string.Empty;
            if (!IsAddress(email))
            {
                problems.Add($"emails[{i}]: '{Shorten(email)}' isn't an email address.");
            }
            else if (!clean.Contains(email, ListingVisibilityRules.EmailComparer))
            {
                clean.Add(email);
            }
        }

        return problems.Count == 0 ? Result.Success<IReadOnlyList<string>>(clean) : Result.Failure<IReadOnlyList<string>>(Invalid(problems));
    }

    /// <summary>Whether <paramref name="email"/> (already trimmed) looks like an address: one <c>@</c> with text on both
    /// sides, no spaces or control characters, a dot in the domain, at most <see cref="EmailMaxLength"/> characters.</summary>
    public static bool IsAddress(string? email) =>
        email is { Length: > 0 and <= EmailMaxLength } && AddressPattern().IsMatch(email);

    /// <summary>FR-482: <c>null</c> when <paramref name="adding"/> new addresses fit beside the <paramref name="current"/>
    /// ones, else 409 <c>LIMIT_EXCEEDED</c>.</summary>
    public static DomainError? CheckLimit(int current, int adding) =>
        current + adding <= MaxInvites
            ? null
            : new DomainError(EngineErrorCodes.LimitExceeded, $"A pack can invite at most {MaxInvites} email addresses; it has {current}.") { Reason = Limit };

    /// <summary>The sent addresses that aren't on the list yet (compared as §4.108 normalises them), in order.</summary>
    public static IReadOnlyList<string> NewAddresses(IEnumerable<string> sent, IEnumerable<string> existing)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(existing);
        var known = existing.ToHashSet(ListingVisibilityRules.EmailComparer);
        return [.. sent.Where(known.Add)];
    }

    private static DomainError Invalid(IReadOnlyList<string> problems) =>
        new(EngineErrorCodes.Validation, "The invite list is invalid.") { Details = problems };

    private static string Shorten(string value) => value.Length <= 60 ? value : value[..60] + "…";

    [GeneratedRegex(@"^[^\s@\p{C}]+@[^\s@\p{C}]+\.[^\s@\p{C}]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();
}

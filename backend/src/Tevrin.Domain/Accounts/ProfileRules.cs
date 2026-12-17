using System.Globalization;
using System.Text;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Accounts;

/// <summary>
/// FR-587 (1.1.0): the display name a user gives on Settings → Profile. It is trimmed, then must be 1–80 characters
/// (Unicode scalar values, so an emoji counts once) with no control characters (Unicode Cc, and the line and paragraph
/// separators). Anything else is 400 <c>VALIDATION</c> on <c>name</c>. Email can't be changed (D-1.1.0-21).
/// </summary>
public static class ProfileRules
{
    public const int MaxDisplayNameLength = 80;

    /// <summary>The field the error names.</summary>
    public const string NameField = "name";

    /// <summary>The trimmed name, or a <c>VALIDATION</c> error on <see cref="NameField"/>.</summary>
    public static Result<string> DisplayName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return Invalid("Enter your name.");
        }

        var length = 0;
        foreach (var rune in trimmed.EnumerateRunes())
        {
            if (IsForbidden(rune))
            {
                return Invalid("Your name can't contain control characters.");
            }

            length++;
        }

        return length > MaxDisplayNameLength
            ? Invalid($"Your name can be at most {MaxDisplayNameLength} characters.")
            : Result.Success(trimmed);
    }

    private static bool IsForbidden(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    private static Result<string> Invalid(string message) =>
        Result.Failure<string>(new DomainError(ErrorCodes.Validation, message) { Field = NameField, Details = [$"{NameField}: {message}"] });
}

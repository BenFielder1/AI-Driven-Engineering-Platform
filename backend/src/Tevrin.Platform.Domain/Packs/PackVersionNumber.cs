using System.Globalization;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>
/// FR-479, §4.104 (1.0.0): a published pack version, <c>x.y.z</c>: three numeric parts with no leading zeros, ordered by
/// semver precedence. Pre-release and build tags (<c>1.0.0-beta</c>, <c>1.0.0+5</c>), a leading <c>v</c> and fewer or more
/// parts are <c>VERSION_INVALID</c>.
/// </summary>
public sealed record PackVersionNumber(int Major, int Minor, int Patch) : IComparable<PackVersionNumber>
{
    /// <summary>The request field a version error names.</summary>
    public const string Field = "version";

    /// <summary>The longest version text accepted (three parts of at most 9 digits each, and two dots).</summary>
    public const int MaxLength = 29;

    /// <summary>The version <paramref name="text"/> names (surrounding spaces ignored), or 400 <c>VERSION_INVALID</c>.</summary>
    public static Result<PackVersionNumber> Parse(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        var parts = trimmed.Split('.');
        if (trimmed.Length is 0 or > MaxLength || parts.Length != 3 || !parts.All(IsNumber))
        {
            return Result.Failure<PackVersionNumber>(new DomainError(
                EngineErrorCodes.VersionInvalid,
                "Enter a version as MAJOR.MINOR.PATCH, for example 1.2.0 (numbers only, no pre-release or build tag).")
            { Field = Field });
        }

        var numbers = parts.Select(p => int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
        return Result.Success(new PackVersionNumber(numbers[0], numbers[1], numbers[2]));
    }

    /// <summary>
    /// FR-479: <c>null</c> when <paramref name="requested"/> is greater than every version in <paramref name="existing"/>
    /// (the pack's published and withdrawn versions: a number is never reused), else 409 <c>VERSION_NOT_GREATER</c> naming
    /// the highest one. Unparseable stored versions are ignored.
    /// </summary>
    public static DomainError? CheckGreater(PackVersionNumber requested, IEnumerable<string> existing)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(existing);
        var highest = Highest(existing);
        return highest is null || requested.CompareTo(highest) > 0
            ? null
            : new DomainError(
                EngineErrorCodes.VersionNotGreater,
                $"The version must be greater than every published version of this pack; the highest is {highest}.")
            { Field = Field };
    }

    /// <summary>The highest of <paramref name="versions"/> by semver precedence, or <c>null</c> when none parses.</summary>
    public static PackVersionNumber? Highest(IEnumerable<string> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions.Select(v => Parse(v)).Where(r => r.IsSuccess).Select(r => r.Value).Max();
    }

    public int CompareTo(PackVersionNumber? other)
    {
        if (other is null)
        {
            return 1;
        }

        var major = Major.CompareTo(other.Major);
        if (major != 0)
        {
            return major;
        }

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    public static bool operator <(PackVersionNumber? left, PackVersionNumber? right) => Compare(left, right) < 0;

    public static bool operator >(PackVersionNumber? left, PackVersionNumber? right) => Compare(left, right) > 0;

    public static bool operator <=(PackVersionNumber? left, PackVersionNumber? right) => Compare(left, right) <= 0;

    public static bool operator >=(PackVersionNumber? left, PackVersionNumber? right) => Compare(left, right) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");

    private static int Compare(PackVersionNumber? left, PackVersionNumber? right) =>
        left is null ? (right is null ? 0 : -1) : left.CompareTo(right);

    /// <summary>1–9 ASCII digits, with no leading zero unless the part is <c>0</c>.</summary>
    private static bool IsNumber(string part) =>
        part.Length is > 0 and <= 9
        && part.All(char.IsAsciiDigit)
        && (part.Length == 1 || part[0] != '0');
}

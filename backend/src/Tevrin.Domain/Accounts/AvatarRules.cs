using System.Buffers.Binary;
using System.Security.Cryptography;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Accounts;

/// <summary>FR-589: the picture types an upload may be, told from its bytes (never its name or Content-Type).</summary>
public enum AvatarImageFormat
{
    Jpeg,
    Png,
    WebP,
}

/// <summary>FR-589: why an upload is <c>AVATAR_INVALID</c> (the problem's <c>reason</c>, snake_case).</summary>
public enum AvatarRejection
{
    /// <summary>No bytes.</summary>
    Empty,

    /// <summary>More than <see cref="AvatarRules.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>Not JPEG, PNG or WebP by its signature (SVG, GIF, HTML, anything else).</summary>
    UnsupportedType,

    /// <summary>An animated PNG or WebP, or a picture of more than one frame.</summary>
    Animated,

    /// <summary>Wider or taller than <see cref="AvatarRules.MaxSide"/>.</summary>
    TooManyPixels,

    /// <summary>The signature matched but the picture doesn't decode.</summary>
    Unreadable,
}

/// <summary>
/// FR-589 (1.1.0), D-1.1.0-22: the profile picture rules. An upload is JPEG, PNG or WebP by its signature, at most 2 MB and
/// 4096 × 4096 px, and a single frame; it is turned the right way up (EXIF orientation), cropped to a centred square,
/// re-encoded as a 256 × 256 WebP with no metadata (≤ 100 KB stored) and addressed by the SHA-256 of what is stored
/// (<c>/api/avatars/{hash}</c>). Everything here is pure; decoding and encoding are the host's image adapter.
/// </summary>
public static class AvatarRules
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public const int MaxSide = 4096;

    /// <summary>The stored picture's side, in pixels.</summary>
    public const int OutputSide = 256;

    /// <summary>The most a stored picture may take (§5 <c>user_avatars</c>).</summary>
    public const int MaxStoredBytes = 100 * 1024;

    public const string ContentType = "image/webp";

    /// <summary>The route prefix pictures are served from.</summary>
    public const string UrlPrefix = "/api/avatars/";

    /// <summary>SHA-256 as lowercase hex.</summary>
    public const int HashLength = 64;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The format the bytes start with, or <see langword="null"/> for any other content.</summary>
    public static AvatarImageFormat? Sniff(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return AvatarImageFormat.Jpeg;
        }

        if (bytes.StartsWith(PngSignature))
        {
            return AvatarImageFormat.Png;
        }

        return bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)
            ? AvatarImageFormat.WebP
            : null;
    }

    /// <summary>
    /// The checks made before anything is decoded: not empty, at most <see cref="MaxBytes"/>, a supported signature and
    /// not animated (an APNG's <c>acTL</c> chunk; a WebP's animation flag or <c>ANIM</c>/<c>ANMF</c> chunk).
    /// </summary>
    public static Result<AvatarImageFormat> Precheck(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return Rejected<AvatarImageFormat>(AvatarRejection.Empty);
        }

        if (bytes.Length > MaxBytes)
        {
            return Rejected<AvatarImageFormat>(AvatarRejection.TooLarge);
        }

        if (Sniff(bytes) is not { } format)
        {
            return Rejected<AvatarImageFormat>(AvatarRejection.UnsupportedType);
        }

        return IsAnimated(format, bytes) ? Rejected<AvatarImageFormat>(AvatarRejection.Animated) : Result.Success(format);
    }

    /// <summary>The checks on what the decoder read from the header, before the pixels are decoded: a size, each side at
    /// most <see cref="MaxSide"/>, and one frame.</summary>
    public static AvatarRejection? CheckHeader(int width, int height, int frameCount)
    {
        if (width <= 0 || height <= 0)
        {
            return AvatarRejection.Unreadable;
        }

        if (width > MaxSide || height > MaxSide)
        {
            return AvatarRejection.TooManyPixels;
        }

        return frameCount > 1 ? AvatarRejection.Animated : null;
    }

    /// <summary>The largest centred square of a <paramref name="width"/> × <paramref name="height"/> picture (already
    /// turned the right way up): its left, top and side.</summary>
    public static (int X, int Y, int Side) CentredSquare(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var side = Math.Min(width, height);
        return ((width - side) / 2, (height - side) / 2, side);
    }

    /// <summary>Whether the orientation swaps width and height (EXIF orientations 5–8: transposed or rotated by 90°).</summary>
    public static bool SwapsSides(int exifOrientation) => exifOrientation is >= 5 and <= 8;

    /// <summary>The address of a stored picture: the SHA-256 of its bytes, lowercase hex.</summary>
    public static string ContentHash(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>Whether <paramref name="value"/> is a content hash (64 lowercase hex characters).</summary>
    public static bool IsContentHash(string? value) =>
        value is { Length: HashLength } && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>The URL a user's picture is shown from (same origin, so the web app's <c>img-src 'self'</c> allows it), or
    /// <see langword="null"/> without an uploaded one: the UI then shows initials. A Git host's picture URL is no longer
    /// shown: the web app's CSP never allowed its host.</summary>
    public static string? Url(string? contentHash) => contentHash is null ? null : UrlPrefix + contentHash;

    /// <summary>The 400 <c>AVATAR_INVALID</c> error for <paramref name="rejection"/>, with the reason.</summary>
    public static DomainError Error(AvatarRejection rejection) =>
        new(ErrorCodes.AvatarInvalid, rejection switch
        {
            AvatarRejection.Empty => "Choose a picture to upload.",
            AvatarRejection.TooLarge => "The picture is larger than 2 MB.",
            AvatarRejection.UnsupportedType => "Use a JPEG, PNG or WebP picture.",
            AvatarRejection.Animated => "Animated pictures can't be used.",
            AvatarRejection.TooManyPixels => $"The picture is larger than {MaxSide} × {MaxSide} pixels.",
            _ => "The picture can't be read.",
        })
        { Reason = rejection.ToWire() };

    private static Result<T> Rejected<T>(AvatarRejection rejection) => Result.Failure<T>(Error(rejection));

    private static bool IsAnimated(AvatarImageFormat format, ReadOnlySpan<byte> bytes) => format switch
    {
        AvatarImageFormat.Png => PngHasAnimationControl(bytes),
        AvatarImageFormat.WebP => WebPIsAnimated(bytes),
        _ => false,
    };

    /// <summary>An APNG has an <c>acTL</c> chunk before its first <c>IDAT</c>.</summary>
    private static bool PngHasAnimationControl(ReadOnlySpan<byte> bytes)
    {
        var offset = PngSignature.Length;
        while (offset + 8 <= bytes.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(offset, 4));
            var type = bytes.Slice(offset + 4, 4);
            if (type.SequenceEqual("acTL"u8))
            {
                return true;
            }

            if (type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8) || length > int.MaxValue - 12)
            {
                return false;
            }

            var next = (long)offset + 12 + length;
            if (next > bytes.Length)
            {
                return false;
            }

            offset = (int)next;
        }

        return false;
    }

    /// <summary>An animated WebP has the animation flag in its <c>VP8X</c> chunk, and <c>ANIM</c>/<c>ANMF</c> chunks.</summary>
    private static bool WebPIsAnimated(ReadOnlySpan<byte> bytes)
    {
        var offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var fourCc = bytes.Slice(offset, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 4, 4));
            if (fourCc.SequenceEqual("ANIM"u8) || fourCc.SequenceEqual("ANMF"u8))
            {
                return true;
            }

            if (fourCc.SequenceEqual("VP8X"u8) && offset + 8 < bytes.Length && (bytes[offset + 8] & 0x02) != 0)
            {
                return true;
            }

            var next = (long)offset + 8 + size + (size % 2);
            if (next > bytes.Length || size > int.MaxValue)
            {
                return false;
            }

            offset = (int)next;
        }

        return false;
    }
}

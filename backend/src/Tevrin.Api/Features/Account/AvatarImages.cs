using SkiaSharp;
using Tevrin.Domain.Accounts;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Api.Features.Account;

/// <summary>FR-589: turns an upload into the picture that is stored, or an <c>AVATAR_INVALID</c> error.</summary>
public interface IAvatarImageProcessor
{
    /// <summary>The 256 × 256 WebP to store (no metadata), or the reason the upload is refused. Waits its turn when other
    /// pictures are being decoded.</summary>
    Task<Result<byte[]>> ProcessAsync(byte[] upload, CancellationToken cancellationToken);
}

/// <summary>
/// FR-589, D-1.1.0-22: <see cref="IAvatarImageProcessor"/> with SkiaSharp (MIT). <see cref="AvatarRules"/> checks the
/// signature, size and animation before anything is decoded; the header's size and frame count are checked before the
/// pixels are (so a 5000 px picture is never decoded). JPEG and WebP pictures are decoded at the smallest scale that covers
/// 256 px. The picture is turned by its EXIF orientation, cropped to its centred square, drawn into a new 256 × 256
/// surface with no colour profile and encoded as lossy WebP: nothing of the upload's metadata (EXIF, GPS, XMP, ICC) is
/// copied. A picture over <see cref="AvatarRules.MaxStoredBytes"/> is encoded again at a lower quality.
/// Memory: a PNG can't be scaled while it is decoded, so a 4096 × 4096 one takes 64 MB of pixels (drawn straight from the
/// decoded bitmap, never copied). The instance is a singleton and decodes at most <see cref="DefaultMaxConcurrentDecodes"/>
/// pictures at a time across the process; a further upload waits for its turn (the per-user rate limit,
/// <c>Auth:RateLimits:AvatarUploadsPer10Minutes</c>, bounds how many there are).
/// </summary>
public sealed class SkiaAvatarImageProcessor(int maxConcurrentDecodes = SkiaAvatarImageProcessor.DefaultMaxConcurrentDecodes)
    : IAvatarImageProcessor, IDisposable
{
    public const int DefaultMaxConcurrentDecodes = 2;

    private static readonly int[] Qualities = [82, 65, 45];

    private readonly SemaphoreSlim _decodes = new(maxConcurrentDecodes, maxConcurrentDecodes);

    /// <summary>How many more pictures may be decoded right now.</summary>
    public int FreeDecodeSlots => _decodes.CurrentCount;

    public async Task<Result<byte[]>> ProcessAsync(byte[] upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        // The cheap checks (signature, size, animation) don't take a slot.
        var precheck = AvatarRules.Precheck(upload);
        if (precheck.IsFailure)
        {
            return Result.Failure<byte[]>(precheck.Error!);
        }

        await _decodes.WaitAsync(cancellationToken);
        try
        {
            return Process(upload);
        }
        finally
        {
            _decodes.Release();
        }
    }

    public void Dispose() => _decodes.Dispose();

    /// <summary>The work of <see cref="ProcessAsync"/>, without waiting for a slot.</summary>
    public static Result<byte[]> Process(byte[] upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var precheck = AvatarRules.Precheck(upload);
        if (precheck.IsFailure)
        {
            return Result.Failure<byte[]>(precheck.Error!);
        }

        using var data = SKData.CreateCopy(upload);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return Rejected(AvatarRejection.Unreadable);
        }

        if (FormatOf(codec.EncodedFormat) != precheck.Value)
        {
            return Rejected(AvatarRejection.UnsupportedType);
        }

        var header = codec.Info;
        if (AvatarRules.CheckHeader(header.Width, header.Height, codec.FrameCount) is { } rejection)
        {
            return Rejected(rejection);
        }

        using var decoded = Decode(codec);
        if (decoded is null)
        {
            return Rejected(AvatarRejection.Unreadable);
        }

        var encoded = Render(decoded, codec.EncodedOrigin);
        return encoded is null ? Rejected(AvatarRejection.Unreadable) : Result.Success(encoded);
    }

    private static AvatarImageFormat? FormatOf(SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Jpeg => AvatarImageFormat.Jpeg,
        SKEncodedImageFormat.Png => AvatarImageFormat.Png,
        SKEncodedImageFormat.Webp => AvatarImageFormat.WebP,
        _ => null,
    };

    /// <summary>The pixels, at the smallest scale the codec supports whose shorter side still covers the output.</summary>
    private static SKBitmap? Decode(SKCodec codec)
    {
        var full = codec.Info;
        var shorter = Math.Min(full.Width, full.Height);
        var size = new SKSizeI(full.Width, full.Height);
        if (shorter > AvatarRules.OutputSide)
        {
            var scaled = codec.GetScaledDimensions((float)AvatarRules.OutputSide / shorter);
            if (Math.Min(scaled.Width, scaled.Height) >= AvatarRules.OutputSide)
            {
                size = scaled;
            }
        }

        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            return null;
        }

        // Immutable, so the image drawn from it shares its pixels rather than copying them.
        bitmap.SetImmutable();
        return bitmap;
    }

    private static byte[]? Render(SKBitmap decoded, SKEncodedOrigin origin)
    {
        var (width, height) = AvatarRules.SwapsSides((int)origin) ? (decoded.Height, decoded.Width) : (decoded.Width, decoded.Height);
        var (x, y, side) = AvatarRules.CentredSquare(width, height);

        var output = new SKImageInfo(AvatarRules.OutputSide, AvatarRules.OutputSide, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(output);
        if (surface is null)
        {
            return null;
        }

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)AvatarRules.OutputSide / side);
        canvas.Translate(-x, -y);
        var orientation = Orientation(origin, decoded.Width, decoded.Height);
        canvas.Concat(in orientation);
        using (var image = SKImage.FromBitmap(decoded))
        {
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var pixels = snapshot.PeekPixels();
        if (pixels is null)
        {
            return null;
        }

        foreach (var quality in Qualities)
        {
            using var webp = pixels.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, quality));
            if (webp is not null && webp.Size <= AvatarRules.MaxStoredBytes)
            {
                return webp.ToArray();
            }
        }

        return null;
    }

    /// <summary>
    /// The matrix from the decoded pixels (<paramref name="width"/> × <paramref name="height"/>) to the picture the right
    /// way up, for each EXIF orientation: x' = ScaleX·x + SkewX·y + TransX, y' = SkewY·x + ScaleY·y + TransY.
    /// </summary>
    public static SKMatrix Orientation(SKEncodedOrigin origin, int width, int height) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    private static Result<byte[]> Rejected(AvatarRejection rejection) => Result.Failure<byte[]>(AvatarRules.Error(rejection));
}

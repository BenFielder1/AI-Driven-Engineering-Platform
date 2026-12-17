using System.Buffers.Binary;
using System.Text;
using SkiaSharp;
using Tevrin.Api.Features.Account;
using Tevrin.Domain.Accounts;
using Tevrin.Domain.Common;

namespace Tevrin.UnitTests.Accounts;

/// <summary>
/// FR-589 (1.1.0, M122): the SkiaSharp picture adapter on real pictures made in the test: the type from the bytes, the
/// 4096 px limit before decoding, EXIF orientation, the centred square, the 256 × 256 WebP and the metadata dropped
/// (a JPEG with GPS EXIF comes out with none).
/// </summary>
public sealed class AvatarImageProcessorTests
{
    private const string GpsMarker = "TEVRIN-GPS-MARKER-51.5N";

    /// <summary>The only RIFF chunks a stored picture may hold: image data, its alpha and the extended header (no EXIF, XMP or ICCP).</summary>
    private static readonly string[] ImageChunks = ["VP8 ", "VP8L", "VP8X", "ALPH"];

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void FR589_JPEG_PNG_and_WebP_become_a_256_px_WebP(SKEncodedImageFormat format)
    {
        var result = SkiaAvatarImageProcessor.Process(Picture(640, 480, format));

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertStoredPicture(result.Value);
    }

    [Fact]
    public void FR589_acceptance_a_JPEG_with_GPS_data_comes_out_with_no_metadata()
    {
        var jpeg = WithExif(Picture(400, 300, SKEncodedImageFormat.Jpeg), orientation: 1);
        Assert.Contains(GpsMarker, Encoding.ASCII.GetString(jpeg), StringComparison.Ordinal);

        var result = SkiaAvatarImageProcessor.Process(jpeg);

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertStoredPicture(result.Value);
        Assert.DoesNotContain(GpsMarker, Encoding.ASCII.GetString(result.Value), StringComparison.Ordinal);
        Assert.DoesNotContain("Exif", Encoding.ASCII.GetString(result.Value), StringComparison.Ordinal);
    }

    [Fact]
    public void FR589_the_EXIF_orientation_is_applied_before_the_crop()
    {
        // 400 × 200, red on the left and blue on the right. Orientation 6 (turn 90° clockwise) puts red on top.
        var jpeg = WithExif(Halves(400, 200), orientation: 6);

        var result = SkiaAvatarImageProcessor.Process(jpeg);

        Assert.True(result.IsSuccess, result.Error?.Message);
        using var output = SKBitmap.Decode(result.Value);
        AssertMostly(output.GetPixel(128, 40), red: true);
        AssertMostly(output.GetPixel(128, 216), red: false);
    }

    [Fact]
    public void FR589_without_orientation_the_centred_square_is_kept()
    {
        var result = SkiaAvatarImageProcessor.Process(Halves(400, 200));

        Assert.True(result.IsSuccess, result.Error?.Message);
        using var output = SKBitmap.Decode(result.Value);
        AssertMostly(output.GetPixel(40, 128), red: true);
        AssertMostly(output.GetPixel(216, 128), red: false);
    }

    [Fact]
    public void FR589_acceptance_a_5000_px_picture_is_AVATAR_INVALID()
    {
        var wide = Picture(5000, 8, SKEncodedImageFormat.Png);

        AssertRefused(SkiaAvatarImageProcessor.Process(wide), AvatarRejection.TooManyPixels);
    }

    [Fact]
    public void FR589_acceptance_an_SVG_is_AVATAR_INVALID() =>
        AssertRefused(SkiaAvatarImageProcessor.Process(Encoding.UTF8.GetBytes("""<?xml version="1.0"?><svg xmlns="http://www.w3.org/2000/svg"/>""")), AvatarRejection.UnsupportedType);

    [Fact]
    public void FR589_a_GIF_is_AVATAR_INVALID() =>
        AssertRefused(SkiaAvatarImageProcessor.Process(Encoding.ASCII.GetBytes("GIF89a\u0001\0\u0001\0\0\0\0;")), AvatarRejection.UnsupportedType);

    [Fact]
    public void FR589_a_picture_that_doesnt_decode_is_AVATAR_INVALID()
    {
        byte[] broken = [0xFF, 0xD8, 0xFF, 0xE0, .. Encoding.ASCII.GetBytes("not really a jpeg at all")];

        AssertRefused(SkiaAvatarImageProcessor.Process(broken), AvatarRejection.Unreadable);
    }

    [Fact]
    public void FR589_a_truncated_picture_is_AVATAR_INVALID()
    {
        var png = Picture(300, 300, SKEncodedImageFormat.Png);

        AssertRefused(SkiaAvatarImageProcessor.Process(png[..(png.Length / 2)]), AvatarRejection.Unreadable);
    }

    [Fact]
    public async Task FR589_decodes_take_a_slot_and_give_it_back()
    {
        using var images = new SkiaAvatarImageProcessor(maxConcurrentDecodes: 1);

        var result = await images.ProcessAsync(Picture(300, 300, SKEncodedImageFormat.Png), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(1, images.FreeDecodeSlots);
    }

    [Fact]
    public async Task FR589_concurrent_decodes_all_finish_and_free_their_slots()
    {
        using var images = new SkiaAvatarImageProcessor(maxConcurrentDecodes: 2);
        var jpegs = Enumerable.Range(0, 6).Select(i => Picture(800 + i, 600, SKEncodedImageFormat.Jpeg)).ToList();

        var results = await Task.WhenAll(jpegs.Select(j => Task.Run(() => images.ProcessAsync(j, TestContext.Current.CancellationToken))));

        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Equal(2, images.FreeDecodeSlots);
    }

    [Fact]
    public async Task FR589_a_cancelled_upload_stops_waiting_for_a_slot()
    {
        using var images = new SkiaAvatarImageProcessor(maxConcurrentDecodes: 1);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => images.ProcessAsync(Picture(64, 64, SKEncodedImageFormat.Png), cancelled.Token));
        Assert.Equal(1, images.FreeDecodeSlots);
    }

    [Fact]
    public async Task FR589_a_refused_upload_doesnt_wait_for_a_slot()
    {
        using var images = new SkiaAvatarImageProcessor(maxConcurrentDecodes: 1);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // The checks before decoding need no slot, so even a cancelled request gets its answer.
        AssertRefused(await images.ProcessAsync(Encoding.UTF8.GetBytes("<svg/>"), cancelled.Token), AvatarRejection.UnsupportedType);
    }

    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, 10, 2, 10, 2)]
    [InlineData(SKEncodedOrigin.TopRight, 10, 2, 390, 2)]
    [InlineData(SKEncodedOrigin.BottomRight, 10, 2, 390, 198)]
    [InlineData(SKEncodedOrigin.BottomLeft, 10, 2, 10, 198)]
    [InlineData(SKEncodedOrigin.LeftTop, 10, 2, 2, 10)]
    [InlineData(SKEncodedOrigin.RightTop, 10, 2, 198, 10)]
    [InlineData(SKEncodedOrigin.RightBottom, 10, 2, 198, 390)]
    [InlineData(SKEncodedOrigin.LeftBottom, 10, 2, 2, 390)]
    public void FR589_each_orientation_maps_the_decoded_pixels_the_right_way_up(SKEncodedOrigin origin, float x, float y, float expectedX, float expectedY)
    {
        // A 400 × 200 picture: where the point (10, 2) lands once the picture is the right way up.
        var matrix = SkiaAvatarImageProcessor.Orientation(origin, 400, 200);

        var mapped = matrix.MapPoint(x, y);

        Assert.Equal(expectedX, mapped.X, 0.5f);
        Assert.Equal(expectedY, mapped.Y, 0.5f);
    }

    private static void AssertStoredPicture(byte[] stored)
    {
        Assert.Equal(AvatarImageFormat.WebP, AvatarRules.Sniff(stored));
        Assert.InRange(stored.Length, 1, AvatarRules.MaxStoredBytes);
        Assert.All(RiffChunks(stored), chunk => Assert.Contains(chunk, ImageChunks));
        using var codec = SKCodec.Create(SKData.CreateCopy(stored));
        Assert.Equal((256, 256), (codec.Info.Width, codec.Info.Height));
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
    }

    private static void AssertRefused(Engine.Domain.Common.Result<byte[]> result, AvatarRejection rejection)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.AvatarInvalid, result.Error!.Code);
        Assert.Equal(Engine.Domain.Common.EnumStrings.ToWire(rejection), result.Error.Reason);
    }

    private static void AssertMostly(SKColor color, bool red)
    {
        if (red)
        {
            Assert.True(color.Red > 180 && color.Blue < 80, $"Expected red, got {color}.");
        }
        else
        {
            Assert.True(color.Blue > 180 && color.Red < 80, $"Expected blue, got {color}.");
        }
    }

    /// <summary>A gradient picture of the given size, encoded as <paramref name="format"/>.</summary>
    private static byte[] Picture(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var paint = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height), [SKColors.Orange, SKColors.Teal], SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(0, 0, width, height, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>A JPEG, red on its left half and blue on its right.</summary>
    private static byte[] Halves(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, width / 2, height, red);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    /// <summary>
    /// <paramref name="jpeg"/> with an EXIF APP1 segment right after its SOI: IFD0 holds the orientation and a GPS IFD
    /// pointer; the GPS IFD holds a latitude reference and a processing method carrying <see cref="GpsMarker"/>.
    /// </summary>
    private static byte[] WithExif(byte[] jpeg, ushort orientation)
    {
        var tiff = new List<byte>();
        void U16(int v)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v);
            tiff.AddRange(b.ToArray());
        }

        void U32(int v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, (uint)v);
            tiff.AddRange(b.ToArray());
        }

        var method = Encoding.ASCII.GetBytes("ASCII\0\0\0" + GpsMarker);
        tiff.AddRange("MM"u8.ToArray());
        U16(42);
        U32(8);

        // IFD0 at 8: orientation, GPS pointer (8 + 2 + 2 × 12 + 4 = 38).
        U16(2);
        U16(0x0112); U16(3); U32(1); U16(orientation); U16(0);
        U16(0x8825); U16(4); U32(1); U32(38);
        U32(0);

        // GPS IFD at 38: latitude ref "N", processing method at 38 + 30 = 68.
        U16(2);
        U16(0x0001); U16(2); U32(2); tiff.AddRange("N\0\0\0"u8.ToArray());
        U16(0x001B); U16(7); U32(method.Length); U32(68);
        U32(0);
        tiff.AddRange(method);

        var payload = new List<byte>("Exif\0\0"u8.ToArray());
        payload.AddRange(tiff);
        var length = payload.Count + 2;
        byte[] app1 = [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload];
        return [.. jpeg[..2], .. app1, .. jpeg[2..]];
    }

    private static List<string> RiffChunks(byte[] webp)
    {
        var chunks = new List<string>();
        var offset = 12;
        while (offset + 8 <= webp.Length)
        {
            chunks.Add(Encoding.ASCII.GetString(webp, offset, 4));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(offset + 4, 4));
            offset += 8 + size + (size % 2);
        }

        return chunks;
    }
}

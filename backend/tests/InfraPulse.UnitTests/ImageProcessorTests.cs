using System.Buffers.Binary;
using InfraPulse.Application.Common;
using InfraPulse.Infrastructure.Files;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace InfraPulse.UnitTests;

public class ImageProcessorTests
{
    private static SkiaImageProcessor Create(UploadOptions? o = null) => new(Options.Create(o ?? new UploadOptions()));

    private static byte[] EncodeJpeg(int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        bmp.Erase(SKColors.Teal);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    /// <summary>Builds an EXIF APP1 segment with Orientation and a GPS IFD (GPSLatitudeRef = "N").</summary>
    private static byte[] ExifSegment(ushort orientation)
    {
        var tiff = new List<byte>();
        void U16(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); tiff.AddRange(b); }
        void U32(int v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)v); tiff.AddRange(b); }

        tiff.AddRange("II"u8.ToArray()); U16(42); U32(8);           // TIFF header, IFD0 at offset 8
        U16(2);                                                    // IFD0: 2 entries
        U16(0x0112); U16(3); U32(1); U16(orientation); U16(0);    // Orientation (SHORT)
        U16(0x8825); U16(4); U32(1); U32(8 + 2 + 24 + 4);          // GPSInfo IFD pointer (LONG)
        U32(0);                                                    // next IFD
        U16(1);                                                    // GPS IFD: 1 entry
        U16(0x0001); U16(2); U32(2); tiff.AddRange("N\0\0\0"u8.ToArray()); // GPSLatitudeRef
        U32(0);

        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var len = payload.Length + 2;
        return [0xFF, 0xE1, (byte)(len >> 8), (byte)(len & 0xFF), .. payload];
    }

    private static byte[] WithExif(byte[] jpeg, ushort orientation) => [.. jpeg[..2], .. ExifSegment(orientation), .. jpeg[2..]];

    private static Task<ProcessedImage> Process(SkiaImageProcessor p, byte[] bytes) =>
        p.ProcessAsync(new MemoryStream(bytes), bytes.Length, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Strips_exif_and_gps_metadata()
    {
        var input = WithExif(EncodeJpeg(40, 30), 1);
        Assert.True(input.AsSpan().IndexOf("Exif\0\0"u8) >= 0, "test input should contain EXIF");

        var result = await Process(Create(), input);

        Assert.Equal("image/jpeg", result.ContentType);
        Assert.True(result.Content.AsSpan().IndexOf("Exif"u8) < 0, "output must not contain EXIF");
    }

    [Fact]
    public async Task Applies_exif_orientation_before_stripping()
    {
        // Orientation 6 (RightTop) = rotate 90° clockwise: a 40x30 stored image is displayed 30x40.
        var result = await Process(Create(), WithExif(EncodeJpeg(40, 30), 6));
        Assert.Equal(30, result.Width);
        Assert.Equal(40, result.Height);
    }

    [Fact]
    public async Task Downscales_to_max_edge()
    {
        var result = await Process(Create(new UploadOptions { OutputMaxEdge = 100 }), EncodeJpeg(400, 200));
        Assert.Equal(100, result.Width);
        Assert.Equal(50, result.Height);
    }

    [Fact]
    public async Task Rejects_non_image_content_even_with_image_extension()
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() => Process(Create(), "GIF89a? not really an image"u8.ToArray()));
        Assert.Contains("file", ex.Errors.Keys);
    }

    [Fact]
    public async Task Rejects_disallowed_format()
    {
        // BMP is decodable by Skia but not on the allow-list.
        var bmpBytes = BuildBmp(8, 8);
        await Assert.ThrowsAsync<ValidationException>(() => Process(Create(), bmpBytes));
    }

    [Fact]
    public async Task Rejects_oversized_dimensions_before_decoding()
    {
        var o = new UploadOptions { MaxDimension = 50 };
        await Assert.ThrowsAsync<ValidationException>(() => Process(Create(o), EncodeJpeg(60, 10)));
    }

    [Fact]
    public async Task Rejects_files_over_byte_limit_even_if_declared_length_lies()
    {
        var bytes = EncodeJpeg(200, 200);
        var p = Create(new UploadOptions { MaxFileBytes = 100 });
        await Assert.ThrowsAsync<ValidationException>(() =>
            p.ProcessAsync(new MemoryStream(bytes), 10, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Placeholder_is_valid_jpeg()
    {
        var img = await Create().CreatePlaceholderAsync("x", 3, TestContext.Current.CancellationToken);
        Assert.Equal(0xFF, img.Content[0]);
        Assert.Equal(0xD8, img.Content[1]);
    }

    private static byte[] BuildBmp(int w, int h)
    {
        var rowSize = (w * 3 + 3) & ~3;
        var size = 54 + rowSize * h;
        var b = new byte[size];
        b[0] = (byte)'B'; b[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(2), size);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(18), w);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(22), h);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(28), 24);
        return b;
    }
}

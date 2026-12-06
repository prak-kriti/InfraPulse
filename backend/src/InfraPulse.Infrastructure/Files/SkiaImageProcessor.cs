using InfraPulse.Application.Common;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace InfraPulse.Infrastructure.Files;

/// <summary>
/// Secure image pipeline (SkiaSharp, MIT licence):
/// <list type="number">
/// <item>hard byte cap while reading — the declared length is not trusted;</item>
/// <item>format detected from file content (not file name / client content-type); only JPEG, PNG and WebP;</item>
/// <item>dimension and pixel-count limits checked from the header <b>before</b> decoding (decompression-bomb guard);</item>
/// <item>EXIF orientation applied, then downscaled to a bounded edge;</item>
/// <item>pixels re-encoded into a brand-new JPEG. Skia never copies source metadata, so EXIF (incl. GPS),
///       XMP, IPTC and ICC data are all discarded.</item>
/// </list>
/// </summary>
public sealed class SkiaImageProcessor(IOptions<UploadOptions> options) : IImageProcessor
{
    private static readonly SKEncodedImageFormat[] AllowedFormats =
        [SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp];

    public async Task<ProcessedImage> ProcessAsync(Stream input, long declaredLength, CancellationToken ct)
    {
        var o = options.Value;
        if (declaredLength == 0) throw ValidationException.For("file", "The file is empty.");
        if (declaredLength > o.MaxFileBytes) throw TooLarge(o);

        var bytes = await ReadBoundedAsync(input, o.MaxFileBytes, ct);
        if (bytes.Length == 0) throw ValidationException.For("file", "The file is empty.");

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw Unsupported();
        if (!AllowedFormats.Contains(codec.EncodedFormat)) throw Unsupported();

        var w = codec.Info.Width;
        var h = codec.Info.Height;
        if (w <= 0 || h <= 0) throw Corrupt();
        if (w > o.MaxDimension || h > o.MaxDimension || (long)w * h > o.MaxPixelCount)
            throw ValidationException.For("file", $"The image dimensions are too large (max {o.MaxDimension}px per side).");

        var decodeInfo = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(decodeInfo);
        var result = codec.GetPixels(decodeInfo, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw Corrupt();

        return Render(bitmap, codec.EncodedOrigin, o.OutputMaxEdge, o.JpegQuality);
    }

    public Task<ProcessedImage> CreatePlaceholderAsync(string label, int seed, CancellationToken ct)
    {
        var random = new Random(seed);
        var baseColor = new SKColor((byte)random.Next(60, 200), (byte)random.Next(60, 200), (byte)random.Next(60, 200));
        var info = new SKImageInfo(640, 480, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(baseColor);
        using var stripe = new SKPaint { Color = baseColor.WithAlpha(255).WithRed((byte)(baseColor.Red * 0.8)), IsAntialias = true, StrokeWidth = 18 };
        for (var x = -480 + (seed % 48); x < 640; x += 48) canvas.DrawLine(x, 0, x + 480, 480, stripe);
        using var ground = new SKPaint { Color = new SKColor(90, 90, 90) };
        canvas.DrawRect(0, 360, 640, 120, ground);
        _ = label; // Placeholders are synthetic; no text is rendered (avoids a font dependency).
        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 75);
        return Task.FromResult(new ProcessedImage(encoded.ToArray(), "image/jpeg", 640, 480));
    }

    /// <summary>Applies EXIF orientation and downscaling in one draw, then encodes a fresh metadata-free JPEG.</summary>
    internal static ProcessedImage Render(SKBitmap source, SKEncodedOrigin origin, int maxEdge, int quality)
    {
        int w = source.Width, h = source.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int ow = swap ? h : w, oh = swap ? w : h;
        var scale = Math.Min(1.0, maxEdge / (double)Math.Max(ow, oh));
        int tw = Math.Max(1, (int)Math.Round(ow * scale)), th = Math.Max(1, (int)Math.Round(oh * scale));

        using var surface = SKSurface.Create(new SKImageInfo(tw, th, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("Could not allocate image surface.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White); // flatten any transparency onto white (JPEG has no alpha)
        canvas.Scale((float)scale);
        ApplyOrientation(canvas, origin, w, h);

        using var image = SKImage.FromBitmap(source);
        using var paint = new SKPaint();
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        canvas.Flush();

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, quality)
            ?? throw new InvalidOperationException("JPEG encoding failed.");
        return new ProcessedImage(encoded.ToArray(), "image/jpeg", tw, th);
    }

    /// <summary>Maps the stored pixel grid (w×h) to the upright orientation described by the EXIF origin.</summary>
    private static void ApplyOrientation(SKCanvas c, SKEncodedOrigin origin, int w, int h)
    {
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: c.Translate(w, 0); c.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: c.Translate(w, h); c.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: c.Translate(0, h); c.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: c.RotateDegrees(90); c.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: c.Translate(h, 0); c.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: c.Translate(h, w); c.RotateDegrees(90); c.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: c.Translate(0, w); c.RotateDegrees(-90); break;
            default: break; // TopLeft: already upright
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream input, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw ValidationException.For("file", $"The file is too large (max {maxBytes / (1024 * 1024)} MB).");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static ValidationException Unsupported() => ValidationException.For("file", "The file is not a supported image (JPEG, PNG or WebP).");
    private static ValidationException Corrupt() => ValidationException.For("file", "The image is corrupt or could not be decoded.");
    private static ValidationException TooLarge(UploadOptions o) =>
        ValidationException.For("file", $"The file is too large (max {o.MaxFileBytes / (1024 * 1024)} MB).");
}

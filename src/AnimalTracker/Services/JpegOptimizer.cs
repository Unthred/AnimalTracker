using SkiaSharp;

namespace AnimalTracker.Services;

/// <param name="IsIncomplete">Part of the photo was missing from the file, for example because it was copied only in part.</param>
public sealed record OptimizedJpeg(byte[] Bytes, bool IsIncomplete);

/// <summary>Turns an uploaded image into a JPEG of limited size without metadata (such as the place it was taken).</summary>
public static class JpegOptimizer
{
    // A small file can hold a huge picture; this keeps one upload from using up the server's memory (4 bytes per pixel).
    private const long MaxPixels = 150_000_000;

    /// <exception cref="InvalidDataException">The bytes are not a readable image, or the picture is too large.</exception>
    public static OptimizedJpeg Optimize(byte[] source, int maxDimensionPx, int quality)
    {
        using var original = Decode(source, out var origin, out var isIncomplete);
        using var picture = Flatten(original, origin, FitWithin(original.Width, original.Height, maxDimensionPx));
        using var encoded = picture.Encode(SKEncodedImageFormat.Jpeg, quality);
        return new OptimizedJpeg(encoded.ToArray(), isIncomplete);
    }

    private static SKBitmap Decode(byte[] source, out SKEncodedOrigin origin, out bool isIncomplete)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("The file is not a supported image.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
            throw new InvalidDataException("The picture has too many pixels.");
        origin = codec.EncodedOrigin;

        var bitmap = new SKBitmap(new SKImageInfo(
            codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        // A photo that was copied only in part keeps the part that is there.
        var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        isIncomplete = result == SKCodecResult.IncompleteInput;
        if (isIncomplete || result == SKCodecResult.Success)
        {
            bitmap.SetImmutable(); // so that drawing it needs no second copy in memory
            return bitmap;
        }

        bitmap.Dispose();
        throw new InvalidDataException("The image is damaged.");
    }

    private static SKSizeI FitWithin(int width, int height, int maxDimensionPx)
    {
        var scale = Math.Min(1d, (double)maxDimensionPx / Math.Max(width, height));
        return new SKSizeI(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>
    /// Draws the picture upright, because the mark that says how a phone was held is lost with the other metadata. JPEG has
    /// no transparency, so transparent parts become white.
    /// </summary>
    /// <param name="size">The size to draw the picture at, before it is turned.</param>
    private static SKImage Flatten(SKBitmap original, SKEncodedOrigin origin, SKSizeI size)
    {
        var upright = IsOnItsSide(origin) ? new SKSizeI(size.Height, size.Width) : size;
        using var surface = SKSurface.Create(new SKImageInfo(
            upright.Width, upright.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        using var image = SKImage.FromBitmap(original);
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.Concat(ToUpright(origin, upright));
        surface.Canvas.DrawImage(
            image,
            SKRect.Create(size.Width, size.Height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return surface.Snapshot();
    }

    private static bool IsOnItsSide(SKEncodedOrigin origin) =>
        origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    // Each origin names the sides of the upright picture where the first row and the first column of the file belong.
    private static SKMatrix ToUpright(SKEncodedOrigin origin, SKSizeI upright)
    {
        float width = upright.Width;
        float height = upright.Height;
        return origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, width, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, width, -1, 0, height, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, height, 0, 0, 1),
            _ => SKMatrix.Identity
        };
    }
}

using AnimalTracker.Services;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using SkiaSharp;

namespace AnimalTracker.Tests;

public sealed class JpegOptimizerTests
{
    [Fact]
    public void Large_picture_is_scaled_down_and_transparent_parts_become_white()
    {
        using var bitmap = new SKBitmap(3000, 1000);
        bitmap.Erase(SKColors.Transparent);

        var jpeg = JpegOptimizer.Optimize(Encode(bitmap), maxDimensionPx: 600, quality: 82);

        using var result = SKBitmap.Decode(jpeg);
        Assert.Equal((600, 200), (result.Width, result.Height));
        Assert.Equal(SKColors.White, result.GetPixel(300, 100));
    }

    [Fact]
    public void Place_where_the_photo_was_taken_is_removed()
    {
        var jpeg = JpegOptimizer.Optimize(ExifMetadataServiceTests.PhotoWithPlace(), maxDimensionPx: 600, quality: 82);

        Assert.Empty(ImageMetadataReader.ReadMetadata(new MemoryStream(jpeg)).OfType<GpsDirectory>());
    }

    [Fact]
    public void Damaged_picture_is_refused()
    {
        using var bitmap = new SKBitmap(200, 200);
        var half = Encode(bitmap)[..100];

        Assert.Throws<InvalidDataException>(() => JpegOptimizer.Optimize(half, maxDimensionPx: 600, quality: 82));
    }

    private static byte[] Encode(SKBitmap bitmap) => bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
}

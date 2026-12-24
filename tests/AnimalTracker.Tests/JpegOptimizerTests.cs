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

        using var result = SKBitmap.Decode(jpeg.Bytes);
        Assert.False(jpeg.IsIncomplete);
        Assert.Equal((600, 200), (result.Width, result.Height));
        Assert.Equal(SKColors.White, result.GetPixel(300, 100));
    }

    [Fact]
    public void Place_where_the_photo_was_taken_is_removed()
    {
        var jpeg = JpegOptimizer.Optimize(ExifMetadataServiceTests.PhotoWithPlace(), maxDimensionPx: 600, quality: 82);

        Assert.Empty(ImageMetadataReader.ReadMetadata(new MemoryStream(jpeg.Bytes)).OfType<GpsDirectory>());
    }

    [Fact]
    public void Photo_that_was_copied_only_in_part_keeps_that_part()
    {
        using var bitmap = new SKBitmap(200, 200);
        bitmap.Erase(SKColors.Red);
        var whole = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray();

        var jpeg = JpegOptimizer.Optimize(whole[..(whole.Length * 3 / 4)], maxDimensionPx: 600, quality: 82);

        using var result = SKBitmap.Decode(jpeg.Bytes);
        Assert.Equal((200, 200), (result.Width, result.Height));
        Assert.True(jpeg.IsIncomplete);
        Assert.InRange(result.GetPixel(100, 5).Red, 240, 255);
        Assert.InRange(result.GetPixel(100, 5).Green, 0, 15);
    }

    [Fact]
    public void File_that_is_no_picture_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => JpegOptimizer.Optimize("no picture"u8.ToArray(), maxDimensionPx: 600, quality: 82));
    }

    private static byte[] Encode(SKBitmap bitmap) => bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
}

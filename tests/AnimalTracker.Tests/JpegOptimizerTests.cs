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

    // A phone held upright often stores the picture on its side, with a mark (1 to 8) that says how to turn it.
    [Theory]
    [InlineData(1, 80, 40, false, false)]
    [InlineData(2, 80, 40, true, false)]
    [InlineData(3, 80, 40, true, true)]
    [InlineData(4, 80, 40, false, true)]
    [InlineData(5, 40, 80, false, false)]
    [InlineData(6, 40, 80, true, false)]
    [InlineData(7, 40, 80, true, true)]
    [InlineData(8, 40, 80, false, true)]
    public void Photo_with_a_rotation_mark_is_stored_upright(byte mark, int width, int height, bool cornerIsRight, bool cornerIsBottom)
    {
        var jpeg = JpegOptimizer.Optimize(PhotoWithRedTopLeftCorner(mark), maxDimensionPx: 80, quality: 95);

        using var result = SKBitmap.Decode(jpeg.Bytes);
        Assert.Equal((width, height), (result.Width, result.Height));
        var corner = result.GetPixel(cornerIsRight ? width - 6 : 5, cornerIsBottom ? height - 6 : 5);
        var opposite = result.GetPixel(cornerIsRight ? 5 : width - 6, cornerIsBottom ? 5 : height - 6);
        Assert.InRange(corner.Green, 0, 60);
        Assert.InRange(opposite.Green, 195, 255);
    }

    private static byte[] PhotoWithRedTopLeftCorner(byte mark)
    {
        using var bitmap = new SKBitmap(160, 80);
        bitmap.Erase(SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var red = new SKPaint { Color = SKColors.Red })
        {
            canvas.DrawRect(0, 0, 40, 40, red);
        }

        var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray();
        byte[] exifWithMark =
        [
            0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8,
            .. "MM"u8, 0, 42, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, mark, 0, 0, 0, 0, 0, 0
        ];
        return [.. jpeg[..2], .. exifWithMark, .. jpeg[2..]];
    }

    private static byte[] Encode(SKBitmap bitmap) => bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
}

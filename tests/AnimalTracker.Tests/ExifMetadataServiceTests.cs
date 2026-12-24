using AnimalTracker.Services;

namespace AnimalTracker.Tests;

public sealed class ExifMetadataServiceTests
{
    // 8 x 8 pixels, taken 2024:04:17 14:30:00 at 51 degrees 30 minutes north, 1 degree 15 minutes west.
    private const string JpegWithExif =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QC6RXhpZgAATU0AKgAAAAgAAodpAAQAAAABAAAAJoglAAQAAAABAAAATAAAAAAAAZADAAIAAAAUAAAAOAAAAAAyMDI0"
        + "OjA0OjE3IDE0OjMwOjAwAAAEAAEAAgAAAAJOAAAAAAIABQAAAAMAAACCAAMAAgAAAAJXAAAAAAQABQAAAAMAAACaAAAAAAAAADMAAAABAAAAHgAAAAEAAAAA"
        + "AAAAAQAAAAEAAAABAAAADwAAAAEAAAAAAAAAAf/bAEMAKBweIx4ZKCMhIy0rKDA8ZEE8Nzc8e1hdSWSRgJmWj4CMiqC05sOgqtqtiozI/8va7vX///+bwf//"
        + "//r/5v3/+P/bAEMBKy0tPDU8dkFBdviljKX4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+P/AABEIAAgACAMBIgAC"
        + "EQEDEQH/xAAfAAABBQEBAQEBAQAAAAAAAAAAAQIDBAUGBwgJCgv/xAC1EAACAQMDAgQDBQUEBAAAAX0BAgMABBEFEiExQQYTUWEHInEUMoGRoQgjQrHBFVLR"
        + "8CQzYnKCCQoWFxgZGiUmJygpKjQ1Njc4OTpDREVGR0hJSlNUVVZXWFlaY2RlZmdoaWpzdHV2d3h5eoOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3"
        + "uLm6wsPExcbHyMnK0tPU1dbX2Nna4eLj5OXm5+jp6vHy8/T19vf4+fr/xAAfAQADAQEBAQEBAQEBAAAAAAAAAQIDBAUGBwgJCgv/xAC1EQACAQIEBAMEBwUE"
        + "BAABAncAAQIDEQQFITEGEkFRB2FxEyIygQgUQpGhscEJIzNS8BVictEKFiQ04SXxFxgZGiYnKCkqNTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1"
        + "dnd4eXqCg4SFhoeIiYqSk5SVlpeYmZqio6Slpqeoqaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2dri4+Tl5ufo6ery8/T19vf4+fr/2gAMAwEAAhEDEQA/"
        + "AMWiiigD/9k=";

    [Fact]
    public async Task TryExtractAsync_empty_stream_returns_no_metadata()
    {
        var sut = new ExifMetadataService();
        await using var ms = new MemoryStream();
        var r = await sut.TryExtractAsync(ms);
        Assert.Null(r.CaptureUtc);
        Assert.Null(r.Latitude);
        Assert.Null(r.Longitude);
    }

    [Fact]
    public async Task TryExtractAsync_parses_capture_time_and_gps_from_valid_jpeg_exif()
    {
        var sut = new ExifMetadataService();
        await using var ms = new MemoryStream(PhotoWithPlace());
        var r = await sut.TryExtractAsync(ms);

        Assert.NotNull(r.CaptureUtc);
        Assert.NotNull(r.Latitude);
        Assert.NotNull(r.Longitude);
        Assert.InRange(r.Latitude!.Value, 51.49, 51.51);
        Assert.InRange(r.Longitude!.Value, -1.26, -1.24);
    }

    [Fact]
    public async Task TryExtractAsync_keeps_the_place_when_the_camera_clock_was_never_set()
    {
        var photo = PhotoWithPlace();
        "0000:00:00 00:00:00"u8.CopyTo(photo.AsSpan(photo.AsSpan().IndexOf("2024:04:17 14:30:00"u8)));

        var r = await new ExifMetadataService().TryExtractAsync(new MemoryStream(photo));

        Assert.Null(r.CaptureUtc);
        Assert.InRange(r.Latitude!.Value, 51.49, 51.51);
        Assert.InRange(r.Longitude!.Value, -1.26, -1.24);
    }

    [Fact]
    public async Task TryExtractAsync_ignores_a_place_that_cannot_exist()
    {
        var photo = PhotoWithPlace();
        byte[] degrees51 = [0, 0, 0, 51, 0, 0, 0, 1];
        photo[photo.AsSpan().IndexOf(degrees51) + 3] = 95;

        var r = await new ExifMetadataService().TryExtractAsync(new MemoryStream(photo));

        Assert.NotNull(r.CaptureUtc);
        Assert.Null(r.Latitude);
        Assert.Null(r.Longitude);
    }

    internal static byte[] PhotoWithPlace() => Convert.FromBase64String(JpegWithExif);
}

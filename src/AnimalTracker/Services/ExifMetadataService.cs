using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace AnimalTracker.Services;

public sealed record ExifExtractResult(
    DateTime? CaptureUtc,
    double? Latitude,
    double? Longitude);

public sealed class ExifMetadataService
{
    public async Task<ExifExtractResult> TryExtractAsync(Stream imageStream, CancellationToken cancellationToken = default)
    {
        if (imageStream.CanSeek)
            imageStream.Position = 0;

        try
        {
            // The reader needs a stream it can move around in; an upload from the browser can only be read forwards.
            await using var buffer = new MemoryStream();
            await imageStream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;

            var directories = ImageMetadataReader.ReadMetadata(buffer);
            var location = TryReadLocation(directories);
            return new ExifExtractResult(TryParseCaptureUtc(directories), location?.Latitude, location?.Longitude);
        }
        catch
        {
            return new ExifExtractResult(null, null, null);
        }
    }

    private static GeoLocation? TryReadLocation(IReadOnlyList<MetadataExtractor.Directory> directories) =>
        directories.OfType<GpsDirectory>().FirstOrDefault() is { } gps
        && gps.TryGetGeoLocation(out var found)
        && found.Latitude is >= -90 and <= 90
        && found.Longitude is >= -180 and <= 180
            ? found
            : null;

    private static DateTime? TryParseCaptureUtc(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        int[] tagsByPreference =
        [
            ExifDirectoryBase.TagDateTimeOriginal,
            ExifDirectoryBase.TagDateTimeDigitized,
            ExifDirectoryBase.TagDateTime
        ];
        foreach (var tag in tagsByPreference)
        {
            var raw = directories.OfType<ExifDirectoryBase>().Select(d => d.GetString(tag)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
            if (raw is not null && TryParseExifDateTime(raw, out var local))
                return DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        }

        return null;
    }

    // Normally "2024:04:17 14:30:00". A camera whose clock was never set writes zeros, which is no date.
    private static bool TryParseExifDateTime(string raw, out DateTime local)
    {
        const int length = 19;
        raw = raw.Trim();
        return DateTime.TryParseExact(
                raw[..Math.Min(raw.Length, length)], "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out local)
            || DateTime.TryParse(raw, out local);
    }
}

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
            var location = directories.OfType<GpsDirectory>().FirstOrDefault() is { } gps && gps.TryGetGeoLocation(out var found)
                ? found
                : (GeoLocation?)null;
            return new ExifExtractResult(TryParseCaptureUtc(directories), location?.Latitude, location?.Longitude);
        }
        catch
        {
            return new ExifExtractResult(null, null, null);
        }
    }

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

    private static bool TryParseExifDateTime(string raw, out DateTime local)
    {
        local = default;
        raw = raw.Trim();
        // "2024:04:17 14:30:00"
        if (raw.Length >= 19 && raw[4] == ':' && raw[7] == ':')
        {
            var y = int.Parse(raw.AsSpan(0, 4));
            var mo = int.Parse(raw.AsSpan(5, 2));
            var d = int.Parse(raw.AsSpan(8, 2));
            var h = int.Parse(raw.AsSpan(11, 2));
            var mi = int.Parse(raw.AsSpan(14, 2));
            var sec = int.Parse(raw.AsSpan(17, 2));
            local = new DateTime(y, mo, d, h, mi, sec, DateTimeKind.Local);
            return true;
        }

        return DateTime.TryParse(raw, out local);
    }
}

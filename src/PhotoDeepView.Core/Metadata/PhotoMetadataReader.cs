using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Metadata;

/// <summary>Résumé des métadonnées utiles à la recherche, plus la liste complète des balises.</summary>
public sealed record PhotoMetadata(
    DateTimeOffset? TakenAt,
    string? CameraModel,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<MetadataEntry> Entries);

/// <summary>Lit toutes les métadonnées (EXIF, IPTC, XMP, GPS…) via MetadataExtractor.</summary>
public sealed class PhotoMetadataReader
{
    public PhotoMetadata Read(string path)
    {
        var directories = ImageMetadataReader.ReadMetadata(path);

        var entries = directories
            .SelectMany(d => d.Tags.Select(t => new MetadataEntry(d.Name, t.Name, t.Description)))
            .ToList();

        var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        DateTimeOffset? takenAt = subIfd is not null
            && subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dt)
            ? new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), TimeSpan.Zero)
            : null;

        var camera = directories.OfType<ExifIfd0Directory>().FirstOrDefault()
            ?.GetDescription(ExifDirectoryBase.TagModel);

        var location = directories.OfType<GpsDirectory>().FirstOrDefault()?.GetGeoLocation();

        return new PhotoMetadata(takenAt, camera, location?.Latitude, location?.Longitude, entries);
    }
}

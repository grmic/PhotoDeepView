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
            .SelectMany(d => d.Tags.Select(t => new MetadataEntry(d.Name, t.Name, SafeDescription(d, t))))
            .ToList();

        // Mots-clés XMP (Lightroom) : à plat (dc:subject) et hiérarchiques (lr:hierarchicalSubject, « Lieux|Suisse »).
        foreach (var xmp in directories.OfType<MetadataExtractor.Formats.Xmp.XmpDirectory>())
        {
            var properties = xmp.GetXmpProperties();
            foreach (var name in (string[])["dc:subject", "lr:hierarchicalSubject"])
            {
                var values = properties.Where(p => p.Key.StartsWith(name + "[", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(p.Value))
                    .Select(p => p.Value.Trim()).Distinct().ToList();
                if (values.Count > 0) entries.Add(new MetadataEntry("XMP", name, string.Join(";", values)));
            }
            // Note (étoiles) et étiquette de couleur écrites par Lightroom, Bridge ou Capture One (2.6 : priorités de l'IA).
            // 2.10 : type de source IPTC (photo, création numérique, image générée par IA), logiciel créateur, commentaire
            // (« Screenshot » sur macOS et iOS) : indices sur la nature de l'image.
            foreach (var name in (string[])["xmp:Rating", "xmp:Label", "Iptc4xmpExt:DigitalSourceType", "xmp:CreatorTool", "exif:UserComment"])
            {
                // Texte simple, ou texte multilingue (« exif:UserComment[1] »).
                var value = properties.TryGetValue(name, out var plain) && !string.IsNullOrWhiteSpace(plain) ? plain
                    : properties.FirstOrDefault(p => p.Key.StartsWith(name + "[", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(p.Value)).Value;
                if (!string.IsNullOrWhiteSpace(value) && !entries.Any(e => e.Directory == "XMP" && e.Tag == name))
                {
                    entries.Add(new MetadataEntry("XMP", name, value.Trim()));
                }
            }
        }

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

    /// <summary>
    /// Description lisible d'une balise. Certains décodeurs de MetadataExtractor plantent sur des valeurs inattendues
    /// (réglages Olympus vides : « startIndex ('-2') must be a non-negative value ») : on garde alors la valeur brute
    /// au lieu de faire échouer toute la photo.
    /// </summary>
    internal static string? SafeDescription(MetadataExtractor.Directory directory, Tag tag)
    {
        try
        {
            return tag.Description;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or FormatException
            or InvalidCastException or OverflowException or NullReferenceException or KeyNotFoundException)
        {
            try
            {
                return directory.GetString(tag.Type);
            }
            catch (Exception inner) when (inner is ArgumentException or IndexOutOfRangeException or FormatException
                or InvalidCastException or OverflowException)
            {
                return null;
            }
        }
    }
}

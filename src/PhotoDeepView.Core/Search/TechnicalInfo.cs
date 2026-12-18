using System.Globalization;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Valeurs techniques d'une photo, tirées de ses métadonnées (EXIF) pour la recherche avancée : marque, objectif,
/// focale, ouverture, sensibilité, vitesse et dimensions dans le sens d'affichage (orientation EXIF appliquée).
/// </summary>
public sealed partial record TechnicalInfo(
    string? Make,
    string? Lens,
    double? FocalMm,
    double? Focal35Mm,
    double? Aperture,
    int? Iso,
    double? ExposureSeconds,
    int? Width,
    int? Height,
    int? Rating = null,
    string? Label = null)
{
    public static readonly TechnicalInfo Empty = new(null, null, null, null, null, null, null, null, null);

    /// <summary>Balises lues (le reste des métadonnées n'est pas utile ici).</summary>
    public static readonly IReadOnlyList<string> Tags =
    [
        "Make", "Lens Model", "Lens", "Focal Length", "Focal Length 35", "F-Number", "Aperture Value", "ISO Speed Ratings",
        "Exposure Time", "Shutter Speed Value", "Exif Image Width", "Exif Image Height", "Image Width", "Image Height", "Orientation",
        "xmp:Rating", "Rating", "xmp:Label",
    ];

    public bool IsEmpty => this == Empty;

    /// <summary>Rapport largeur / hauteur dans le sens d'affichage (null si les dimensions sont inconnues).</summary>
    public double? Ratio => Width > 0 && Height > 0 ? (double)Width.Value / Height.Value : null;

    public static TechnicalInfo FromEntries(IEnumerable<MetadataEntry> entries)
    {
        string? make = null, lens = null;
        double? focal = null, focal35 = null, aperture = null, apertureValue = null, exposure = null, shutterValue = null;
        int? iso = null, exifWidth = null, exifHeight = null, rating = null;
        string? label = null;
        var rotated = false;
        var sizes = new Dictionary<string, (int? W, int? H)>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            if (string.IsNullOrWhiteSpace(e.Value)) continue;
            var value = e.Value.Trim();
            switch (e.Tag)
            {
                case "Make" when e.Directory.StartsWith("Exif IFD0", StringComparison.Ordinal):
                    make ??= value;
                    break;
                case "Lens Model":
                    lens = value;
                    break;
                case "Lens" when value.Any(char.IsLetter):
                    lens ??= value; // nom d'objectif des notes du fabricant, si l'EXIF n'a pas « Lens Model »
                    break;
                case "Focal Length" when e.Directory.StartsWith("Exif", StringComparison.Ordinal):
                    focal ??= Number(value);
                    break;
                case "Focal Length 35":
                    focal35 ??= Number(value);
                    break;
                case "F-Number":
                    aperture ??= Number(value);
                    break;
                case "Aperture Value":
                    apertureValue ??= Number(value);
                    break;
                case "ISO Speed Ratings":
                    if (Number(value) is { } i && i is > 0 and < 10_000_000) iso ??= (int)i;
                    break;
                case "Exposure Time":
                    exposure ??= Seconds(value);
                    break;
                case "Shutter Speed Value":
                    shutterValue ??= Seconds(value);
                    break;
                case "Exif Image Width":
                    exifWidth ??= Pixels(value);
                    break;
                case "Exif Image Height":
                    exifHeight ??= Pixels(value);
                    break;
                case "Image Width":
                    sizes[e.Directory] = (Pixels(value), sizes.GetValueOrDefault(e.Directory).H);
                    break;
                case "Image Height":
                    sizes[e.Directory] = (sizes.GetValueOrDefault(e.Directory).W, Pixels(value));
                    break;
                case "xmp:Rating":
                case "Rating" when e.Directory.StartsWith("Exif IFD0", StringComparison.Ordinal):
                    // -1 = rejetée dans Lightroom ; 0 à 5 étoiles.
                    if (Number(value) is { } stars && stars <= 5) rating ??= value.TrimStart().StartsWith('-') ? -1 : (int)stars;
                    break;
                case "xmp:Label":
                    label ??= value;
                    break;
                case "Orientation" when e.Directory.StartsWith("Exif IFD0", StringComparison.Ordinal):
                    rotated = value.Contains("90", StringComparison.Ordinal) || value.Contains("270", StringComparison.Ordinal);
                    break;
            }
        }

        int? width = exifWidth, height = exifHeight;
        if (width is not > 0 || height is not > 0)
        {
            // Sans EXIF : la plus grande image décrite (JPEG, PNG, HEIF…), pas un aperçu intégré.
            var best = sizes.Values.Where(s => s.W > 0 && s.H > 0).OrderByDescending(s => (long)s.W!.Value * s.H!.Value).FirstOrDefault();
            (width, height) = (best.W, best.H);
        }
        if (rotated && width > 0 && height > 0) (width, height) = (height, width);

        return new TechnicalInfo(make, lens, Positive(focal), Positive(focal35), Positive(aperture ?? apertureValue), iso,
            Positive(exposure ?? shutterValue), width > 0 ? width : null, height > 0 ? height : null, rating, label);
    }

    private static double? Positive(double? value) => value is > 0 and < 100_000 ? value : null;

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^\s*(\d+(?:[.,]\d+)?)\s*/\s*(\d+(?:[.,]\d+)?)")]
    private static partial Regex FractionPattern();

    /// <summary>Premier nombre du texte (« f/2.8 » → 2,8 ; « 50 mm » → 50 ; « 6000 pixels » → 6000).</summary>
    public static double? Number(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var m = NumberPattern().Match(text);
        return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Durée d'exposition en secondes (« 1/250 sec », « 1/250 », « 2 sec », « 0.5 s »).</summary>
    public static double? Seconds(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var m = FractionPattern().Match(text);
        if (m.Success)
        {
            var a = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            var b = double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            return b > 0 ? a / b : null;
        }
        return Number(text);
    }

    private static int? Pixels(string text) => Number(text) is { } v && v is >= 1 and < 1_000_000 ? (int)v : null;

    /// <summary>Vitesse lisible : « 1/250 s » ou « 2 s ».</summary>
    public static string FormatSeconds(double seconds) =>
        seconds >= 0.3
            ? seconds.ToString("0.#", CultureInfo.InvariantCulture) + " s"
            : "1/" + Math.Round(1 / seconds).ToString(CultureInfo.InvariantCulture) + " s";
}

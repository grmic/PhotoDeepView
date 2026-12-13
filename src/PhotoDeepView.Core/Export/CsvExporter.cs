using System.Globalization;
using System.Text;

namespace PhotoDeepView.Core.Export;

/// <summary>
/// Tableau CSV des fiches, prêt pour Excel, Numbers ou LibreOffice en français : séparateur « ; »,
/// UTF-8 avec BOM (accents lus correctement par Excel), une ligne par photo.
/// </summary>
public static class CsvExporter
{
    public const char Separator = ';';

    private static readonly string[] Header =
    [
        "Fichier", "Chemin", "Date de prise de vue", "Appareil", "Latitude", "Longitude", "Couleur",
        "Description", "Éléments visibles", "Personnes", "Catalogues Lightroom", "Taille (octets)", "Fiche modifiée à la main",
    ];

    public static void Write(string path, IReadOnlyList<ExportItem> items)
    {
        using var stream = File.Create(path);
        Write(stream, items);
    }

    public static void Write(Stream stream, IReadOnlyList<ExportItem> items)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true) { NewLine = "\r\n" };
        writer.WriteLine(Line(Header));
        foreach (var item in items)
        {
            var p = item.Photo;
            writer.WriteLine(Line(
            [
                item.FileName,
                p.Path,
                item.TakenAt,
                p.CameraModel ?? string.Empty,
                p.Latitude?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                p.Longitude?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                item.ColorLabel,
                p.Description ?? string.Empty,
                item.Elements,
                string.Join(", ", item.People),
                string.Join(" | ", item.Catalogs),
                p.SizeBytes.ToString(CultureInfo.InvariantCulture),
                p.UserEdited ? "oui" : "non",
            ]));
        }
    }

    private static string Line(IEnumerable<string> fields) => string.Join(Separator, fields.Select(Escape));

    /// <summary>Guillemets si le champ contient le séparateur, un guillemet ou un retour à la ligne (RFC 4180).</summary>
    internal static string Escape(string field)
    {
        // Une cellule qui commence par = + - @ serait interprétée comme une formule par un tableur : on la neutralise.
        if (field.Length > 0 && "=+-@".Contains(field[0], StringComparison.Ordinal) && !double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            field = "'" + field;
        }
        return field.IndexOfAny([Separator, '"', '\n', '\r']) >= 0
            ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : field;
    }
}

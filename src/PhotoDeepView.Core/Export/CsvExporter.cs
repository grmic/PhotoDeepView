using System.Globalization;
using System.Text;

namespace PhotoDeepView.Core.Export;

/// <summary>
/// Tableau CSV des fiches, prêt pour Excel, Numbers ou LibreOffice : séparateur « ; » (Excel en français) ou « , »
/// (Excel en anglais, selon les réglages régionaux du système), UTF-8 avec BOM (accents lus correctement par Excel),
/// une ligne par photo.
/// </summary>
public static class CsvExporter
{
    public const char Separator = ';';

    /// <summary>Une colonne par attribut choisi (<see cref="ExportFields"/>), dans l'ordre ; vide : le choix par défaut.</summary>
    public static void Write(string path, IReadOnlyList<ExportItem> items, IReadOnlyList<string>? fields = null, char separator = Separator)
    {
        using var stream = File.Create(path);
        Write(stream, items, fields, separator);
    }

    /// <summary>Séparateur attendu par le tableur du système : celui des réglages régionaux, s'il est « ; » ou « , ».</summary>
    public static char SystemSeparator(CultureInfo culture) =>
        culture.TextInfo.ListSeparator is [var c] && c is ',' or ';' ? c : Separator;

    public static void Write(Stream stream, IReadOnlyList<ExportItem> items, IReadOnlyList<string>? fields = null, char separator = Separator)
    {
        var columns = ExportFields.Resolve(fields);
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true) { NewLine = "\r\n" };
        writer.WriteLine(Line(columns.Select(c => c.Label), separator));
        foreach (var item in items) writer.WriteLine(Line(columns.Select(c => c.Value(item).Trim()), separator));
    }

    private static string Line(IEnumerable<string> fields, char separator) =>
        string.Join(separator, fields.Select(f => Escape(f, separator)));

    /// <summary>Guillemets si le champ contient le séparateur, un guillemet ou un retour à la ligne (RFC 4180).</summary>
    internal static string Escape(string field, char separator = Separator)
    {
        // Une cellule qui commence par = + - @ (ou tabulation, retour chariot) serait interprétée comme une formule
        // par un tableur : on la neutralise.
        if (field.Length > 0 && "=+-@\t\r".Contains(field[0], StringComparison.Ordinal) && !double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            field = "'" + field;
        }
        return field.IndexOfAny([separator, '"', '\n', '\r']) >= 0
            ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : field;
    }
}

using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PhotoDeepView.Core.Export;

/// <summary>Textes longs (description, éléments, chat) sous chaque photo de la planche-contact.</summary>
public enum ContactSheetDescription
{
    /// <summary>Aucun texte long, même s'il est coché dans les attributs.</summary>
    None,

    /// <summary>Le début, sur quatre lignes au plus : toutes les cases ont la même hauteur.</summary>
    Short,

    /// <summary>En entier : la case s'allonge, et la planche continue sur les pages suivantes.</summary>
    Full,
}

/// <summary>Réglages de la planche-contact.</summary>
public sealed record ContactSheetOptions
{
    public string Title { get; init; } = "Planche-contact";

    /// <summary>Photos par ligne (2 à 6).</summary>
    public int Columns { get; init; } = 4;

    public ContactSheetDescription Description { get; init; } = ContactSheetDescription.Full;

    /// <summary>Attributs imprimés sous chaque photo, dans l'ordre (clés de <see cref="ExportFields"/>). Vide : le choix par défaut.</summary>
    public IReadOnlyList<string> Fields { get; init; } = [];

    public int EffectiveColumns => Math.Clamp(Columns, 2, 6);
}

/// <summary>
/// Planche-contact PDF (A4) : vignettes en grille avec les attributs choisis (nom, date, personnes, description, Lightroom…).
/// Les vignettes sont recalculées depuis les fichiers (RAW : aperçu embarqué) ; une photo illisible garde sa case, sans image.
/// </summary>
public static class ContactSheet
{
    private const int DescriptionLength = 160;

    static ContactSheet()
    {
        // Licence Community de QuestPDF : gratuite pour un particulier (voir la documentation d'architecture).
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static async Task CreateAsync(string path, IReadOnlyList<ExportItem> items, ContactSheetOptions options,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var preparer = new MagickImagePreparer(maxLongSide: 600, jpegQuality: 80);
        var images = new byte[]?[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = items[i].Photo.Path;
            try
            {
                images[i] = File.Exists(file) && preparer.CanPrepare(file)
                    ? (await preparer.PrepareAsync(file, cancellationToken).ConfigureAwait(false)).Bytes
                    : null;
            }
            catch (Exception ex) when (ex is ImageMagick.MagickException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                images[i] = null;
            }
            progress?.Report(i + 1);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Run(() => Build(items, images, options).GeneratePdf(path), cancellationToken).ConfigureAwait(false);
    }

    private static Document Build(IReadOnlyList<ExportItem> items, byte[]?[] images, ContactSheetOptions options)
    {
        var columns = options.EffectiveColumns;
        var fields = ExportFields.Resolve(options.Fields);
        var imageHeight = 520f / columns; // en points : cases à peu près carrées sur A4
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontSize(columns >= 5 ? 6.5f : 7.5f));
            page.Header().PaddingBottom(8).Row(row =>
            {
                row.RelativeItem().Text(options.Title).FontSize(16).SemiBold();
                row.AutoItem().AlignBottom().Text(L.F("{0} photo(s) — {1}", items.Count, Today())).FontSize(9).FontColor(Colors.Grey.Darken1);
            });
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    for (var i = 0; i < columns; i++) c.RelativeColumn();
                });
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    var image = images[i];
                    // Description complète : une case très longue peut continuer sur la page suivante.
                    var container = table.Cell().Padding(4);
                    if (options.Description != ContactSheetDescription.Full) container = container.ShowEntire();
                    container.Column(cell =>
                    {
                        var frame = cell.Item().Height(imageHeight).Background(Colors.Grey.Lighten4);
                        if (image is not null) frame.AlignCenter().AlignMiddle().Image(image).FitArea();
                        else frame.AlignCenter().AlignMiddle().Text(L.T("aperçu indisponible")).FontColor(Colors.Grey.Darken1);
                        var first = true;
                        foreach (var (field, value) in ExportFields.Values(item, fields))
                        {
                            if (field.LongText && options.Description == ContactSheetDescription.None) continue;
                            var text = Labelled(field) ? L.F("{0} : {1}", field.Label, value) : value;
                            var line = cell.Item().PaddingTop(first ? 2 : 0);
                            first = false;
                            if (field.Key == "name") line.Text(text).SemiBold().ClampLines(1);
                            else if (!field.LongText) line.Text(text).FontColor(Colors.Grey.Darken2).ClampLines(3);
                            else if (options.Description == ContactSheetDescription.Short) line.Text(Shorten(text)).FontColor(Colors.Grey.Darken3).ClampLines(4);
                            else line.Text(text).FontColor(Colors.Grey.Darken3);
                        }
                    });
                }
            });
            page.Footer().AlignCenter().Text(t =>
            {
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        }));
    }

    /// <summary>Le nom, la date, les personnes et la description se passent d'intitulé ; les autres attributs l'affichent.</summary>
    /// <summary>Date du jour, au format de la langue de l'interface.</summary>
    internal static string Today() => DateTime.Now.ToString(L.IsEnglish ? "yyyy-MM-dd" : "dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    internal static bool Labelled(ExportField field) => field.Key is not ("name" or "date" or "people" or "description");

    internal static string Shorten(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        if (text.Length <= DescriptionLength) return text;
        var cut = text.LastIndexOf(' ', DescriptionLength);
        return text[..(cut > DescriptionLength / 2 ? cut : DescriptionLength)] + "…";
    }
}

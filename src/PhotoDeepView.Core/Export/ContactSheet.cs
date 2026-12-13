using PhotoDeepView.Core.Imaging;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PhotoDeepView.Core.Export;

/// <summary>Description sous chaque photo de la planche-contact.</summary>
public enum ContactSheetDescription
{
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

    public int EffectiveColumns => Math.Clamp(Columns, 2, 6);
}

/// <summary>
/// Planche-contact PDF (A4) : vignettes en grille avec nom, date, personnes et, en option, la description.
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
        var imageHeight = 520f / columns; // en points : cases à peu près carrées sur A4
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontSize(columns >= 5 ? 6.5f : 7.5f));
            page.Header().PaddingBottom(8).Row(row =>
            {
                row.RelativeItem().Text(options.Title).FontSize(16).SemiBold();
                row.AutoItem().AlignBottom().Text($"{items.Count} photo(s) — {DateTime.Now:dd/MM/yyyy}").FontSize(9).FontColor(Colors.Grey.Darken1);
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
                        else frame.AlignCenter().AlignMiddle().Text("aperçu indisponible").FontColor(Colors.Grey.Darken1);
                        cell.Item().PaddingTop(2).Text(item.FileName).SemiBold().ClampLines(1);
                        var line = string.Join(" · ", new[] { item.TakenAt, string.Join(", ", item.People) }.Where(s => s.Length > 0));
                        if (line.Length > 0) cell.Item().Text(line).FontColor(Colors.Grey.Darken2).ClampLines(2);
                        var description = DescriptionText(item.Photo.Description);
                        if (description.Length > 0 && options.Description == ContactSheetDescription.Short)
                        {
                            cell.Item().Text(Shorten(description)).FontColor(Colors.Grey.Darken3).ClampLines(4);
                        }
                        else if (description.Length > 0 && options.Description == ContactSheetDescription.Full)
                        {
                            cell.Item().Text(description).FontColor(Colors.Grey.Darken3);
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

    /// <summary>
    /// Description à imprimer : sans la ligne technique « Sujet principal : … » (elle sert à la recherche),
    /// paragraphes gardés séparés.
    /// </summary>
    internal static string DescriptionText(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;
        var lines = description.ReplaceLineEndings("\n").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("Sujet principal", StringComparison.OrdinalIgnoreCase));
        return string.Join("\n", lines);
    }

    internal static string Shorten(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        if (text.Length <= DescriptionLength) return text;
        var cut = text.LastIndexOf(' ', DescriptionLength);
        return text[..(cut > DescriptionLength / 2 ? cut : DescriptionLength)] + "…";
    }
}

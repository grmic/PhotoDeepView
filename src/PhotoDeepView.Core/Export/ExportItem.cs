using System.Globalization;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Export;

/// <summary>
/// Tout ce qu'on peut exporter d'une photo : sa fiche, les métadonnées, l'inventaire, les personnes,
/// les références Lightroom et les réponses du chat enregistrées.
/// </summary>
public sealed record ExportItem(PhotoRecord Photo, string Elements, IReadOnlyList<string> People, IReadOnlyList<string> Catalogs)
{
    public IReadOnlyList<LightroomReference> LightroomRefs { get; init; } = [];

    public IReadOnlyList<MetadataEntry> Metadata { get; init; } = [];

    public IReadOnlyList<Annotation> ChatAnswers { get; init; } = [];

    /// <summary>Mots-clés du thésaurus (renommés et fusionnés), sans la hiérarchie.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>Textes de publication validés (légende, réseaux, texte alternatif), toutes langues.</summary>
    public IReadOnlyList<Publishing.PublishText> PublishTexts { get; init; } = [];

    /// <summary>Texte de publication de ce type : dans la langue de l'interface s'il existe, sinon le premier.</summary>
    public string PublishText(string kind)
    {
        var texts = PublishTexts.Where(t => t.Kind == kind).ToList();
        return (texts.FirstOrDefault(t => t.Language.StartsWith(L.Language, StringComparison.OrdinalIgnoreCase)) ?? texts.FirstOrDefault())?.Text
            ?? string.Empty;
    }

    /// <summary>Traductions de la description (toutes langues).</summary>
    public IReadOnlyList<Translation.DescriptionTranslation> Translations { get; init; } = [];

    /// <summary>Tirages et ventes de la photo.</summary>
    public IReadOnlyList<Sales.PrintRecord> Prints { get; init; } = [];

    /// <summary>Nature de l'image (2.10) : photo, illustration, dessin…</summary>
    public Nature.ImageNature Nature { get; init; }

    public string NatureLabel => Nature == Core.Nature.ImageNature.Unknown ? string.Empty : Core.Nature.Natures.Label(Nature);

    /// <summary>Collection exportée (vide si l'export vient d'une recherche ou d'une sélection).</summary>
    public string Collection { get; init; } = string.Empty;

    public string FileName => System.IO.Path.GetFileName(Photo.Path);

    public string TakenAt => Photo.TakenAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

    public string ColorLabel => Photo.ColorMode switch
    {
        ColorMode.Color => L.T("couleur"),
        ColorMode.BlackAndWhite => L.T("noir et blanc"),
        ColorMode.Toned => L.T("monochrome teinté"),
        _ => string.Empty,
    };

    /// <summary>Fiches des photos demandées, dans l'ordre donné ; les photos qui ne sont plus dans la base sont passées.</summary>
    public static IReadOnlyList<ExportItem> Collect(PhotoDatabase database, IEnumerable<long> ids, string? collection = null)
    {
        var items = new List<ExportItem>();
        foreach (var id in ids.Distinct())
        {
            if (database.GetById(id) is not { } photo) continue;
            var refs = database.GetLightroomRefs(id);
            items.Add(new ExportItem(photo,
                PhotoElements.FormatForDisplay(database.GetElements(id).Groups),
                database.GetPersonNamesOfPhoto(id),
                refs.Select(r => r.CatalogPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                LightroomRefs = refs,
                Metadata = database.GetMetadata(id),
                ChatAnswers = database.GetAnnotations(id),
                Keywords = database.GetKeywordNamesOfPhoto(id),
                PublishTexts = database.GetPublishTexts(id),
                Translations = database.GetTranslations(id),
                Prints = database.GetPrintRecords(id),
                Nature = database.GetNature(id).Nature,
                Collection = collection ?? string.Empty,
            });
        }
        return items;
    }

    /// <summary>Valeur d'une balise de métadonnées (premier répertoire qui l'a), ou vide.</summary>
    public string Tag(params string[] names)
    {
        foreach (var name in names)
        {
            var entry = Metadata.FirstOrDefault(e => string.Equals(e.Tag, name, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(e.Value));
            if (entry is not null) return entry.Value!.Trim();
        }
        return string.Empty;
    }
}

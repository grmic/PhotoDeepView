using System.Globalization;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Export;

/// <summary>Tout ce qu'on exporte d'une photo : sa fiche, l'inventaire, les personnes et les catalogues Lightroom.</summary>
public sealed record ExportItem(PhotoRecord Photo, string Elements, IReadOnlyList<string> People, IReadOnlyList<string> Catalogs)
{
    public string FileName => System.IO.Path.GetFileName(Photo.Path);

    public string TakenAt => Photo.TakenAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

    public string ColorLabel => Photo.ColorMode switch
    {
        ColorMode.Color => "couleur",
        ColorMode.BlackAndWhite => "noir et blanc",
        ColorMode.Toned => "monochrome teinté",
        _ => string.Empty,
    };

    /// <summary>Fiches des photos demandées, dans l'ordre donné ; les photos qui ne sont plus dans la base sont passées.</summary>
    public static IReadOnlyList<ExportItem> Collect(PhotoDatabase database, IEnumerable<long> ids)
    {
        var items = new List<ExportItem>();
        foreach (var id in ids.Distinct())
        {
            if (database.GetById(id) is not { } photo) continue;
            items.Add(new ExportItem(photo,
                PhotoElements.Format(database.GetElements(id).Groups),
                database.GetPersonNamesOfPhoto(id),
                database.GetLightroomRefs(id).Select(r => r.CatalogPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
        }
        return items;
    }
}

using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// Images gardées pour consulter une photo dont le fichier n'est pas accessible (disque externe débranché) :
/// aperçu de 1600 px s'il a été préparé, sinon la plus grande vignette déjà en cache.
/// </summary>
public static class OfflineImages
{
    public const int PreviewSize = 1600;

    private static string DataFolder => SettingsStore.DefaultDataFolder;

    /// <summary>Aperçus pour la consultation hors ligne (dossier « previews » des données de l'application).</summary>
    public static ThumbnailCache Previews { get; } = new(Path.Combine(DataFolder, "previews"), PreviewSize);

    /// <summary>Octets JPEG de la meilleure image gardée pour cette photo, ou null.</summary>
    public static byte[]? FindCached(PhotoRecord photo)
    {
        if (!ThumbnailCache.IsSha256(photo.Sha256)) return null; // base piégée : jamais de chemin hors du dossier
        foreach (var path in new[]
                 {
                     Previews.PathFor(photo),
                     Path.Combine(DataFolder, "thumbnails", $"{photo.Sha256}-512.jpg"),
                     Path.Combine(DataFolder, "thumbnails", $"{photo.Sha256}-192.jpg"),
                 })
        {
            try
            {
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
            catch (IOException)
            {
            }
        }
        return null;
    }

    /// <summary>Phrase qui explique pourquoi le fichier n'est pas lu (disque débranché ou fichier introuvable).</summary>
    public static string Explain(PhotoRecord photo, bool hasCachedImage)
    {
        var state = FileChecker.StateOf(photo.Path);
        var reason = state == FileState.Offline && VolumeInfo.ExternalRootOf(photo.Path) is { } root
            ? L.F("Photo hors ligne : le disque « {0} » n'est pas branché.", VolumeInfo.DisplayName(root))
            : L.T("Fichier introuvable à ce chemin (déplacé, renommé ou supprimé). Fichier › Vérifier les fichiers… peut le retrouver.");
        return hasCachedImage ? reason + " " + L.T("Image enregistrée affichée.") : reason;
    }
}

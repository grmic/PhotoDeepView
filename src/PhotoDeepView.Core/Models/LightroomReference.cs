namespace PhotoDeepView.Core.Models;

/// <summary>Une photo référencée dans un catalogue Lightroom.</summary>
/// <param name="CatalogPath">Chemin du fichier .lrcat.</param>
/// <param name="FilePath">Chemin complet de la photo tel que Lightroom l'enregistre.</param>
/// <param name="LightroomFileId">Identifiant interne (AgLibraryFile.id_local).</param>
public sealed record LightroomReference(string CatalogPath, string FilePath, long LightroomFileId);

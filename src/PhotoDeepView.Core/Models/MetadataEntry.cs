namespace PhotoDeepView.Core.Models;

/// <summary>Une balise de métadonnées brute (EXIF, IPTC, XMP, GPS…).</summary>
/// <param name="Directory">Groupe d'origine, par exemple « Exif IFD0 » ou « XMP ».</param>
/// <param name="Tag">Nom de la balise.</param>
/// <param name="Value">Valeur lisible.</param>
public sealed record MetadataEntry(string Directory, string Tag, string? Value);

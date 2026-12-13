using PhotoDeepView.Core.Localization;
namespace PhotoDeepView.Core.Models;

/// <summary>Une photo référencée dans un catalogue Lightroom.</summary>
/// <param name="CatalogPath">Chemin du fichier .lrcat.</param>
/// <param name="FilePath">Chemin complet de la photo tel que Lightroom l'enregistre.</param>
/// <param name="LightroomFileId">Identifiant interne (AgLibraryFile.id_local).</param>
public sealed record LightroomReference(string CatalogPath, string FilePath, long LightroomFileId)
{
    /// <summary>Date de prise de vue selon Lightroom (Adobe_images.captureTime), heure locale de l'appareil.</summary>
    public DateTime? CaptureTime { get; init; }

    /// <summary>Appareil selon Lightroom.</summary>
    public string? CameraModel { get; init; }

    /// <summary>Comment cette référence a été reliée à la photo indexée.</summary>
    public LightroomMatch Match { get; init; } = LightroomMatch.ExactPath;

    /// <summary>Texte affiché dans la fiche.</summary>
    public string MatchLabel => Match.ToFrench();
}

/// <summary>Degré de certitude du lien entre une photo indexée et un catalogue Lightroom.</summary>
public enum LightroomMatch
{
    /// <summary>Même fichier (même chemin).</summary>
    ExactPath = 0,

    /// <summary>Même nom de fichier (extension ignorée) et même date de prise de vue : certain.</summary>
    NameAndDate = 1,

    /// <summary>Même nom de fichier, sans date pour confirmer : probable.</summary>
    NameOnly = 2,
}

public static class LightroomMatchExtensions
{
    public static string ToFrench(this LightroomMatch match) => match switch
    {
        LightroomMatch.ExactPath => L.T("même fichier"),
        LightroomMatch.NameAndDate => L.T("même nom et même date de prise de vue (certain)"),
        _ => L.T("même nom seulement (probable)"),
    };
}
